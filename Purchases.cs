using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Notch.Core.Activities;
using Notch.Core.Plugins;
using Activity = Notch.Core.Activities.Activity;

namespace UnstableMcNotch;

/// <summary>What https://unstablemc.gg/api/notch/purchases.json returns (with the purchase alert key).</summary>
internal sealed record PurchaseFeed
{
    public PurchaseTotals? Today { get; init; }
    public PurchaseTotals? Month { get; init; }
    public IReadOnlyList<Purchase> Orders { get; init; } = [];
    public IReadOnlyList<OnlinePlayer> Online { get; init; } = [];
    public IReadOnlyList<string> StaffOnline { get; init; } = [];
    public PerfPart? Perf { get; init; }
    public ModerationPart? Moderation { get; init; }
}

/// <summary>Main's health from the /admin/perf sampler.</summary>
internal sealed record PerfPart
{
    public bool Running { get; init; }
    public double Tps { get; init; }
    public double TpsMedian { get; init; }
    public double Mspt { get; init; }
    public int Regions { get; init; }
    public double MainCpu { get; init; }
    public long MainMem { get; init; }
    public long MainMemMax { get; init; }
    public double HostCpu { get; init; }
    public long HostMemUsed { get; init; }
    public long HostMemTotal { get; init; }
}

internal sealed record ModerationPart
{
    public int ReportsOpen { get; init; }
    public int ReportsClaimed { get; init; }
    public int AppealsOpen { get; init; }
    public IReadOnlyList<ReportPart> LatestReports { get; init; } = [];
}

internal sealed record ReportPart
{
    public long Id { get; init; }
    public string Target { get; init; } = "";
    public string Reporter { get; init; } = "";
    public string Reason { get; init; } = "";
    public string Status { get; init; } = "";
}

internal sealed record OnlinePlayer
{
    public string Name { get; init; } = "";
    public string? Head { get; init; }
}

internal sealed record PurchaseTotals
{
    public long Cents { get; init; }
    public int Count { get; init; }
    public long GoalCents { get; init; }
}

internal sealed record Purchase
{
    public string Id { get; init; } = "";
    public string Buyer { get; init; } = "Someone";
    public string? Head { get; init; }
    public string What { get; init; } = "an item";
    public long Cents { get; init; }
    public string AmountText { get; init; } = "";
    public bool Renewal { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
}

internal sealed class PurchaseClient : IDisposable
{
    public const string Endpoint = "https://unstablemc.gg/api/notch/purchases.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public PurchaseClient(string key, string version)
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"wnotch-unstablemc/{version}");
    }

    public async Task<PurchaseFeed> GetAsync(CancellationToken cancel)
    {
        using HttpResponseMessage res = await _http.GetAsync(Endpoint, cancel).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new PurchaseKeyException();
        }

        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<PurchaseFeed>(Json, cancel).ConfigureAwait(false) ?? new PurchaseFeed();
    }

    /// <summary>The buyer's head for the pill; null when it cannot be had. Sent without the key.</summary>
    public static async Task<byte[]?> GetHeadAsync(string? url, CancellationToken cancel)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            byte[] data = await http.GetByteArrayAsync(uri, cancel).ConfigureAwait(false);
            return data.Length is > 0 and < 512 * 1024 ? data : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}

internal sealed class PurchaseKeyException() : Exception("The purchase alert key was refused.");

/// <summary>
/// Polls the purchase feed and plays an alert for each new purchase: the buyer's head and what they
/// bought in the pill, and a glow animation. Purchases already there when it first looks are only
/// remembered, and ones older than six hours are never announced.
/// </summary>
internal sealed class PurchaseAlerts : IDisposable
{
    private const string AlertId = "purchase";
    private const string SeenKey = "seenPurchases";
    private const int MaxSeen = 300;
    private const int MaxSeparately = 3;
    private static readonly TimeSpan Freshness = TimeSpan.FromHours(6);
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33);
    private static readonly GlowColor Brand = new(0xE0, 0x20, 0xF0);

    private readonly IPluginHost _host;
    private readonly PluginOptions _options;
    private readonly Action _changed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<IReadOnlyList<Purchase>> _queue = Channel.CreateUnbounded<IReadOnlyList<Purchase>>();
    private readonly Lock _gate = new();
    private readonly LinkedList<string> _seenOrder = new();
    private readonly HashSet<string> _seen = [];
    private PurchaseClient? _client;

    public PurchaseAlerts(IPluginHost host, PluginOptions options, Action changed)
    {
        _host = host;
        _options = options;
        _changed = changed;
        foreach (string id in host.Settings.Get<string[]>(SeenKey, []) ?? [])
        {
            Remember(id);
        }
    }

    public PurchaseFeed? Feed { get; private set; }

    /// <summary>Why there are no purchases to show; null when all is well or alerts are off.</summary>
    public string? Problem { get; private set; }

    public bool Enabled => _options.PurchaseKey is not null;

    public void Start()
    {
        _ = Task.Run(() => PlayLoopAsync(_stop.Token));
        if (_options.PurchaseKey is null)
        {
            Problem = _options.PurchaseKeyProblem;
            return;
        }

        _client = new PurchaseClient(_options.PurchaseKey, _host.Manifest.Version ?? "1");
        _ = Task.Run(() => PollLoopAsync(_stop.Token));
    }

    public void Test() => _queue.Writer.TryWrite(
    [
        new Purchase { Id = "test", Buyer = "Steve", What = "Flame Rank", Cents = 2040, AmountText = "$20.40", CompletedAt = DateTimeOffset.Now, Head = "https://crafthead.net/helm/MHF_Steve/64" },
    ]);

    private async Task PollLoopAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try
            {
                PurchaseFeed feed = await _client!.GetAsync(cancel).ConfigureAwait(false);
                Accept(feed);
                Problem = null;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (PurchaseKeyException)
            {
                SetProblem("The purchase alert key is wrong. Check it in Notch Settings.");
            }
            catch (Exception e)
            {
                SetProblem("Could not check purchases. Trying again shortly.", e);
            }

            _changed();
        }
        while (await timer.WaitForNextTickAsync(cancel).ConfigureAwait(false));
    }

    private void SetProblem(string message, Exception? e = null)
    {
        if (Problem != message)
        {
            _host.Log.Warn(e is null ? message : $"{message} ({e.GetType().Name}: {e.Message})");
        }

        Problem = message;
    }

    private void Accept(PurchaseFeed feed)
    {
        List<Purchase> fresh = [];
        bool firstRun;
        lock (_gate)
        {
            firstRun = _seen.Count == 0;
            DateTimeOffset now = DateTimeOffset.Now;
            foreach (Purchase p in feed.Orders.Where(o => o.Id.Length > 0).Reverse())
            {
                if (Remember(p.Id) && !firstRun && now - p.CompletedAt < Freshness)
                {
                    fresh.Add(p);
                }
            }

            Feed = feed;
        }

        if (firstRun)
        {
            _host.Log.Info($"Purchase alerts on; {feed.Orders.Count} earlier purchases will not be announced.");
        }

        if (fresh.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            _host.Settings.Set(SeenKey, _seenOrder.ToArray());
        }

        _host.Log.Info($"{fresh.Count} new purchase(s).");
        if (fresh.Count > MaxSeparately)
        {
            _queue.Writer.TryWrite(fresh);
        }
        else
        {
            foreach (Purchase p in fresh)
            {
                _queue.Writer.TryWrite([p]);
            }
        }
    }

    private bool Remember(string id)
    {
        lock (_gate)
        {
            if (!_seen.Add(id))
            {
                return false;
            }

            _seenOrder.AddLast(id);
            while (_seenOrder.Count > MaxSeen)
            {
                _seen.Remove(_seenOrder.First!.Value);
                _seenOrder.RemoveFirst();
            }

            return true;
        }
    }

    private async Task PlayLoopAsync(CancellationToken cancel)
    {
        try
        {
            await foreach (IReadOnlyList<Purchase> next in _queue.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                try
                {
                    await AnnounceAsync(next, cancel).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    _host.Log.Error("Could not play a purchase alert.", e);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task AnnounceAsync(IReadOnlyList<Purchase> purchases, CancellationToken cancel)
    {
        long total = purchases.Sum(p => p.Cents);
        bool big = _options.BigPurchaseCents > 0 && total >= _options.BigPurchaseCents;
        double scale = big ? 1.6 : 1;
        ICelebration? celebration = Celebrations.Named(_options.Animation);
        double seconds = celebration is null ? 4 : Math.Max(4, (celebration.Duration * scale) + 1.5);

        Purchase first = purchases[0];
        string title;
        string detail;
        byte[]? head = null;
        if (purchases.Count == 1)
        {
            string verb = first.Cents == 0 ? "claimed" : first.Renewal ? "renewed" : "bought";
            title = $"{first.Buyer} {verb} {first.What}";
            detail = first.AmountText;
            head = await PurchaseClient.GetHeadAsync(first.Head, cancel).ConfigureAwait(false);
        }
        else
        {
            title = $"{purchases.Count} new purchases";
            detail = Money(total);
        }

        _host.Activities.Publish(new Activity
        {
            Id = AlertId,
            Tier = ActivityTier.Transient,
            Title = big ? $"Big buy! {title}" : title,
            Detail = detail,
            Glyph = big ? "" : "", // FavoriteStar / ShoppingCart
            Image = head,
            Glow = celebration is null ? new Glow(Brand, GlowPattern.Flash) : null,
            Lifetime = TimeSpan.FromSeconds(seconds),
            PillEntrance = big ? PillEntrance.Bounce : PillEntrance.Pop,
            PillEffect = PillEffect.Glint,
        });

        if (celebration is not null)
        {
            await PlayAsync(celebration, scale, cancel).ConfigureAwait(false);
        }
        else
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), cancel).ConfigureAwait(false);
        }

        // A short pause, so two purchases in a row read as two.
        await Task.Delay(TimeSpan.FromSeconds(1.2), cancel).ConfigureAwait(false);
    }

    private async Task PlayAsync(ICelebration celebration, double scale, CancellationToken cancel)
    {
        double duration = celebration.Duration * scale;
        var clock = Stopwatch.StartNew();
        try
        {
            while (clock.Elapsed.TotalSeconds < duration)
            {
                // Nothing is drawn while the notch is expanded; skip the work but keep the timing.
                if (!_host.Shell.IsExpanded)
                {
                    _host.Glow.Set(celebration.Frame(clock.Elapsed.TotalSeconds, scale));
                }

                await Task.Delay(FrameInterval, cancel).ConfigureAwait(false);
            }
        }
        finally
        {
            _host.Glow.Clear();
        }
    }

    public static string Money(long cents) => "$" + (cents / 100m).ToString("N2", System.Globalization.CultureInfo.InvariantCulture).Replace(".00", "");

    public void Dispose()
    {
        _stop.Cancel();
        _queue.Writer.TryComplete();
        _client?.Dispose();
        _host.Glow.Clear();
    }
}
