using System.Diagnostics;
using System.Runtime.CompilerServices;
using Notch.Core.Activities;
using Notch.Core.Plugins;
using Activity = Notch.Core.Activities.Activity;

namespace UnstableMcNotch;

/// <summary>
/// Keeps UnstableMC in view all day. The glance row of the pill shows players online, the time to the
/// next KOTH, the daily restart when it is near, a store sale and any server that is down. A card,
/// a page and a Home widget show the same with the latest news and links, and short notices say
/// when a post goes up, a server goes down or comes back, or KOTH or the restart is about to start.
/// </summary>
/// <remarks>
/// Everything comes from one public call, https://unstablemc.gg/api/notch.json, which needs no key.
/// Between checks the countdowns are worked out locally, so they keep moving when the site is slow.
/// </remarks>
public sealed class UnstableMcPlugin : INotchPlugin
{
    private const string PageId = "unstablemc";
    private const string CardId = "unstablemc";
    private const string WidgetTypeId = "overview";
    private const string SeenNewsKey = "lastNewsUrl";

    private static readonly TimeSpan RenderInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan KothWarning = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RestartWarning = TimeSpan.FromMinutes(10);

    private static readonly GlowColor Brand = new(0xE0, 0x20, 0xF0);
    private static readonly GlowColor Online = new(0x4A, 0xDE, 0x80);

    // Segoe Fluent Icons.
    private const string GlyphPeople = "";
    private const string GlyphFlag = "";
    private const string GlyphRestart = "";
    private const string GlyphTag = "";
    private const string GlyphWarning = "";
    private const string GlyphInfo = "";
    private const string GlyphCopy = "";
    private const string GlyphGlobe = "";
    private const string GlyphSpeed = "\uEC4A";
    private const string GlyphCart = "\uE7BF";
    private const string GlyphMail = "\uE715";
    private const string GlyphAddFriend = "\uE8FA";
    private const string GlyphShield = "\uEA18";

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();

    private IPluginHost? _host;
    private PluginOptions _options = new();
    private ServerInfoClient? _client;
    private ServerInfo? _info;
    private DateTimeOffset? _lastOk;
    private string? _error;
    private bool? _wasOnline;
    private HashSet<string> _wasDown = [];
    private DateTimeOffset? _kothWarned;
    private DateTimeOffset? _restartWarned;
    private Timer? _renderTimer;
    private PurchaseAlerts? _purchases;

    // The drawn tab and widget (Windows only). Typed object so nothing here needs WPF until they are made.
    private Func<object>? _pageView;
    private Func<object>? _widgetView;
    private object? _pageDash;
    private object? _widgetDash;
    private Func<object>? _pillView;
    private object? _pillDash;
    private PillModel? _pillModel;
    private DashboardModel? _model;
    private byte[]? _logo;
    private bool _lagWarned;

    public void Start(IPluginHost host)
    {
        _host = host;
        _options = PluginOptions.Load(host.Settings, host.Log);
        _client = new ServerInfoClient(host.Manifest.Version ?? "1");

        host.Widgets.Register(new PluginWidgetType
        {
            Id = WidgetTypeId,
            Name = "UnstableMC",
            Description = "Players online, next KOTH, restart and the latest post",
            Glyph = GlyphPeople,
            Single = true,
            Placed = _ => RenderWidgets(),
            VisibleChanged = (_, visible) => { if (visible) { RenderWidgets(); } },
        });

        _purchases = new PurchaseAlerts(host, _options, () => Guard(Render));
        _purchases.Start();

        RegisterPalette(host);
        if (!_options.ClassicLook && OperatingSystem.IsWindows())
        {
            CreateViews(host);
        }

        _ = Task.Run(async () =>
        {
            _logo = await PurchaseClient.GetHeadAsync(Fallback.Site + "/favicon-32.png", _stop.Token).ConfigureAwait(false);
            Guard(Render);
        });
        Render();

        // Once, so it is clear the plugin is running even before anything shows in the pill.
        if (!host.Settings.Get("welcomed", false))
        {
            host.Settings.Set("welcomed", true);
            host.Shell.Notify("UnstableMC plugin is on", "Players, KOTH and more show in the pill", GlyphPeople, Brand, TimeSpan.FromSeconds(6));
        }

        _renderTimer = new Timer(_ => Guard(Render), null, RenderInterval, RenderInterval);
        _ = Task.Run(() => PollLoopAsync(_stop.Token));
    }

    public void Stop()
    {
        _stop.Cancel();
        _renderTimer?.Dispose();
        _client?.Dispose();
        _purchases?.Dispose();
    }

    // ---- Fetching -------------------------------------------------------------------------------

    private async Task PollLoopAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.PollSeconds));
        do
        {
            try
            {
                ServerInfo info = await _client!.GetAsync(cancel).ConfigureAwait(false);
                Accept(info);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                bool changed;
                lock (_gate)
                {
                    changed = _error is null;
                    _error = "Could not reach unstablemc.gg. Trying again shortly.";
                }

                if (changed)
                {
                    _host?.Log.Warn($"Fetch failed: {e.GetType().Name}: {e.Message}");
                }
            }

            Guard(Render);
        }
        while (await timer.WaitForNextTickAsync(cancel).ConfigureAwait(false));
    }

    private void Accept(ServerInfo info)
    {
        IPluginHost host = _host!;
        bool online = info.Server?.Online ?? false;
        HashSet<string> down = [.. info.Health?.Down ?? []];
        bool first;
        bool? wasOnline;
        HashSet<string> wasDown;
        lock (_gate)
        {
            first = _info is null;
            wasOnline = _wasOnline;
            wasDown = _wasDown;
            _info = info;
            _lastOk = DateTimeOffset.Now;
            _error = null;
            _wasOnline = online;
            _wasDown = down;
        }

        if (first)
        {
            host.Log.Info($"Connected: {(online ? $"{info.Server!.Players} online" : "server not answering")}.");
        }

        // Server down / back: only on a change, never on the first check.
        if (wasOnline is bool before && before != online)
        {
            host.Shell.Notify(online ? "UnstableMC is back up" : "UnstableMC is down",
                online ? Format.Players(info.Server!.Players) : "Not answering pings",
                online ? GlyphPeople : GlyphWarning, online ? Online : GlowColor.Red, TimeSpan.FromSeconds(6));
        }
        else if (!first)
        {
            foreach (string name in down.Except(wasDown))
            {
                host.Shell.Notify($"{name} is down", "unstablemc.gg/status", GlyphWarning, GlowColor.Red, TimeSpan.FromSeconds(6));
            }

            foreach (string name in wasDown.Except(down))
            {
                host.Shell.Notify($"{name} is back up", null, GlyphInfo, Online, TimeSpan.FromSeconds(4));
            }
        }

        // New post: remembered across restarts, so a post is announced once.
        NewsPost? latest = info.News.FirstOrDefault();
        if (latest is not null && latest.Url.Length > 0)
        {
            string seen = host.Settings.Get(SeenNewsKey, "");
            if (seen != latest.Url)
            {
                host.Settings.Set(SeenNewsKey, latest.Url);
                bool fresh = DateTimeOffset.Now - latest.Date < TimeSpan.FromHours(12);
                if (seen.Length > 0 && fresh && _options.NotifyNews)
                {
                    host.Shell.Notify($"New post: {latest.Title}", "UnstableMC news", GlyphInfo, Brand, TimeSpan.FromSeconds(6));
                }
            }
        }
    }

    // ---- Showing --------------------------------------------------------------------------------

    private sealed record Snapshot(
        ServerInfo? Info,
        string? Error,
        DateTimeOffset? LastOk,
        DateTimeOffset Koth,
        DateTimeOffset Restart,
        LinksPart Links);

    private Snapshot Take()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        lock (_gate)
        {
            // The site's times when there are any, else worked out here (same rules: hourly KOTH, 07:00 UTC restart).
            DateTimeOffset koth = Format.RollForward(_info?.Schedule?.Koth ?? Format.NextUtc(now), TimeSpan.FromHours(1), now);
            DateTimeOffset restart = Format.RollForward(_info?.Schedule?.Restart ?? Format.NextUtc(now, 7), TimeSpan.FromDays(1), now);
            return new Snapshot(_info, _error, _lastOk, koth, restart, _info?.Links ?? new LinksPart());
        }
    }

    private void Render()
    {
        IPluginHost? host = _host;
        if (host is null || _stop.IsCancellationRequested)
        {
            return;
        }

        Snapshot s = Take();
        DateTimeOffset now = DateTimeOffset.Now;
        PublishGlance(host, s, now);
        Warn(host, s, now);

        host.Cards.Set(new PluginCard
        {
            Id = CardId,
            Label = "UnstableMC",
            Value = s.Info?.Server is { } srv ? (srv.Online ? Format.Players(srv.Players) : "Down") : "…",
            Detail = $"KOTH in {Format.Until(s.Koth - now)} · Restart {Format.LocalTime(s.Restart, now)}",
            Color = s.Info?.Server is { Online: false } ? GlowColor.Red : Online,
            Clicked = () => host.Pages.Open(PageId),
        });

        PluginPage page = BuildPage(host, s, now);
        if (_pageView is not null)
        {
            _model = BuildModel(s, now);
            page = page with { View = _pageView, Stats = [], Blocks = [], Status = page.Status };
            PushModel(_model);
        }

        host.Pages.Set(page);
        RenderWidgets(s, now);
    }

    private void PublishGlance(IPluginHost host, Snapshot s, DateTimeOffset now)
    {
        ServerPart? server = s.Info?.Server;
        bool offline = server is { Online: false } || (s.Info is null && s.Error is not null);

        void Glance(string id, bool show, int order, string glyph, Func<string> title, byte[]? image = null)
        {
            if (!show)
            {
                host.Activities.Remove(id);
                return;
            }

            host.Activities.Publish(new Activity
            {
                Id = id,
                Tier = ActivityTier.Glance,
                Title = title(),
                Glyph = glyph,
                Image = image,
                Order = order,
                OpensPage = PageId,
            });
        }

        // Shows "Down" in place of the player count, whatever the players option says: that one matters.
        Glance("players", !DrawnOn() && (offline || (_options.ShowPlayers && server is not null)), 10,
            offline ? GlyphWarning : GlyphPeople,
            () => offline ? (s.Info is null ? "UnstableMC unreachable" : "UnstableMC down") : Format.Players(server!.Players),
            offline ? null : _logo);

        IReadOnlyList<string> down = s.Info?.Health?.Down ?? [];
        Glance("health", !DrawnOn() && !offline && down.Count > 0, 11, GlyphWarning,
            () => down.Count == 1 ? $"{down[0]} down" : $"{down.Count} servers down");

        // Owner mode needs the private feed; until it answers (or without a key) the player items show.
        PurchaseFeed? feed = _purchases?.Feed;
        bool owner = _options.PillMode == "Owner" && feed is not null;
        bool drawn = owner && _pillView is not null && _options.ClosedPill == "Drawn";
        PublishDrawnPill(host, s, feed, drawn, offline);
        PublishSegments(host, s, feed, owner, offline, now);

        // Player items.
        Glance("koth", !owner && _options.ShowKoth && !offline, 20, GlyphFlag, () => $"KOTH {Format.Until(s.Koth - now)}");

        TimeSpan toRestart = s.Restart - now;
        Glance("restart", _options.RestartHours > 0 && toRestart <= TimeSpan.FromHours(owner ? Math.Min(1, _options.RestartHours) : _options.RestartHours), owner ? 60 : 30, GlyphRestart,
            () => $"Restart {Format.Until(toRestart)}");

        SalePart? sale = s.Info?.Sale;
        Glance("sale", !owner && _options.ShowSale && sale is not null && sale.Ends > now, 40, GlyphTag,
            () => $"{sale!.Percent}% off store");

        // Owner items, in order of how much they matter at a glance.
        PerfPart? perf = feed?.Perf;
        bool lagging = perf is { Running: true } && perf.Tps < 18;
        Glance("tps", owner && !drawn && perf is { Running: true }, 12, lagging ? GlyphWarning : GlyphSpeed,
            () => lagging ? $"TPS {perf!.Tps:0.0}" : $"{perf!.Tps:0} TPS · {perf.Mspt:0} ms");

        Glance("money", owner && !drawn, 20, GlyphCart, () => $"{PurchaseAlerts.Money(feed!.Today?.Cents ?? 0)} today");

        ModerationPart? mod = feed?.Moderation;
        int waiting = (mod?.ReportsOpen ?? 0) + (mod?.ReportsClaimed ?? 0);
        Glance("reports", owner && !drawn && waiting > 0, 30, GlyphFlag, () => waiting == 1 ? "1 report" : $"{waiting} reports");
        Glance("appeals", owner && !drawn && mod is { AppealsOpen: > 0 }, 31, GlyphMail,
            () => mod!.AppealsOpen == 1 ? "1 appeal" : $"{mod.AppealsOpen} appeals");

        ActivityPart? activity = s.Info?.Activity;
        Glance("new", owner && !drawn && activity?.Today is not null, 40, GlyphAddFriend, () => $"{activity!.Today!.New:N0} new");

        int staff = feed?.StaffOnline.Count ?? 0;
        Glance("staff", owner && !drawn, 50, GlyphShield, () => staff == 0 ? "No staff on" : staff == 1 ? "1 staff on" : $"{staff} staff on");

        WarnOwner(host, feed);
    }

    private bool DrawnOn() => _options.PillMode == "Owner" && _purchases?.Feed is not null && _pillView is not null && _options.ClosedPill == "Drawn";

    /// <summary>
    /// Owner mode: one Ongoing activity whose middle the plugin draws (API 12), so the closed pill is a strip of
    /// server facts. Music, timers and alerts still take the pill as usual; the strip comes back after them.
    /// </summary>
    private void PublishDrawnPill(IPluginHost host, Snapshot s, PurchaseFeed? feed, bool drawn, bool offline)
    {
        if (!drawn)
        {
            host.Activities.Remove("dash");
            return;
        }

        int reports = (feed?.Moderation?.ReportsOpen ?? 0) + (feed?.Moderation?.ReportsClaimed ?? 0);
        _pillModel = new PillModel
        {
            Online = offline ? false : s.Info?.Server?.Online,
            Players = s.Info?.Server?.Players ?? 0,
            Series = s.Info?.Activity?.Series ?? [],
            Tps = feed?.Perf is { Running: true } p ? p.Tps : null,
            Mspt = feed?.Perf?.Mspt,
            Today = feed is null ? null : PurchaseAlerts.Money(feed.Today?.Cents ?? 0),
            Reports = reports,
            Staff = feed?.StaffOnline.Count ?? 0,
            Down = s.Info?.Health?.Down ?? [],
        };
        PushPill(_pillModel);

        // Only the first publish counts as new, so the entrance plays once and updates don't jump ahead of music.
        host.Activities.Publish(new Activity
        {
            Id = "dash",
            Tier = ActivityTier.Ongoing,
            Title = offline ? "UnstableMC down" : $"{Format.Players(_pillModel.Players)} · {_pillModel.Tps:0} TPS · {_pillModel.Today} today · {reports} reports",
            Glyph = GlyphPeople,
            PillView = _pillView,
            PillWidth = PillView.Width,
            PillEntrance = PillEntrance.Slide,
            PillEffect = PillEffect.None,
            OpensPage = PageId,
        });
    }

    /// <summary>Up to four info strip segments, which Notch shows beside whatever has the pill.</summary>
    private void PublishSegments(IPluginHost host, Snapshot s, PurchaseFeed? feed, bool owner, bool offline, DateTimeOffset now)
    {
        if (!_options.InfoStrip)
        {
            host.Pill.Clear();
            return;
        }

        ServerPart? server = s.Info?.Server;
        host.Pill.SetSegment(new PluginPillSegment
        {
            Id = "players",
            Glyph = offline ? GlyphWarning : GlyphPeople,
            Text = offline ? "Down" : (server?.Players ?? 0).ToString("N0"),
            Detail = offline ? null : "online",
            Color = offline ? GlowColor.Red : new GlowColor(0x4A, 0xDE, 0x80),
            TintText = offline,
            Order = 10,
            ToolTip = server is null ? "UnstableMC" : $"UnstableMC: {Format.Players(server.Players)}, Java and Bedrock",
        });

        if (owner && feed is not null)
        {
            if (feed.Perf is { Running: true } p)
            {
                bool bad = p.Tps < 18;
                host.Pill.SetSegment(new PluginPillSegment
                {
                    Id = "second",
                    Glyph = bad ? GlyphWarning : GlyphSpeed,
                    Text = p.Tps >= 19.95 ? "20" : p.Tps.ToString("0.0"),
                    Detail = "TPS",
                    Color = p.Tps >= 18 ? new GlowColor(0x4A, 0xDE, 0x80) : p.Tps >= 15 ? GlowColor.Amber : GlowColor.Red,
                    TintText = bad,
                    Progress = Math.Clamp(p.Tps / 20, 0, 1),
                    Order = 11,
                    ToolTip = $"Main: {p.Tps:0.0} TPS, {p.Mspt:0.0} ms worst",
                });
            }
            else
            {
                host.Pill.RemoveSegment("second");
            }

            long goal = feed.Month?.GoalCents ?? 0;
            host.Pill.SetSegment(new PluginPillSegment
            {
                Id = "third",
                Glyph = GlyphCart,
                Text = PurchaseAlerts.Money(feed.Today?.Cents ?? 0),
                Detail = "today",
                Color = Brand,
                Progress = goal > 0 ? Math.Clamp((feed.Month?.Cents ?? 0) / (double)goal, 0, 1) : null,
                Order = 12,
                ToolTip = $"This month {PurchaseAlerts.Money(feed.Month?.Cents ?? 0)} of {PurchaseAlerts.Money(goal)}",
            });

            int reports = (feed.Moderation?.ReportsOpen ?? 0) + (feed.Moderation?.ReportsClaimed ?? 0);
            host.Pill.SetSegment(new PluginPillSegment
            {
                Id = "fourth",
                Glyph = GlyphFlag,
                Text = reports.ToString(),
                Detail = reports == 1 ? "report" : "reports",
                Color = reports > 0 ? GlowColor.Amber : null,
                Order = 13,
            });
        }
        else
        {
            host.Pill.SetSegment(new PluginPillSegment { Id = "second", Glyph = GlyphFlag, Text = Format.Until(s.Koth - now), Detail = "KOTH", Order = 11 });
            host.Pill.SetSegment(new PluginPillSegment { Id = "third", Glyph = GlyphRestart, Text = Format.LocalTime(s.Restart, now), Detail = "restart", Order = 12 });
            if (s.Info?.Sale is { } sale && sale.Ends > now)
            {
                host.Pill.SetSegment(new PluginPillSegment { Id = "fourth", Glyph = GlyphTag, Text = $"{sale.Percent}%", Detail = "off", Color = Brand, Order = 13 });
            }
            else
            {
                host.Pill.RemoveSegment("fourth");
            }
        }
    }

    /// <summary>Owner notices: each new report once, and main dropping under 15 TPS (again once it is back over 18).</summary>
    private void WarnOwner(IPluginHost host, PurchaseFeed? feed)
    {
        if (feed is null)
        {
            return;
        }

        long newest = feed.Moderation?.LatestReports.Select(r => r.Id).DefaultIfEmpty(0).Max() ?? 0;
        long seen = host.Settings.Get("lastReportId", 0L);
        if (newest > seen)
        {
            host.Settings.Set("lastReportId", newest);
            ReportPart? report = feed.Moderation!.LatestReports.FirstOrDefault(r => r.Id == newest);
            if (seen > 0 && report is not null)
            {
                host.Shell.Notify($"Report: {report.Target.TrimStart('.')}", $"{report.Reason} · by {report.Reporter.TrimStart('.')}", GlyphFlag, GlowColor.Amber, TimeSpan.FromSeconds(7));
            }
        }

        if (feed.Perf is { Running: true } perf)
        {
            if (perf.Tps < 15 && !_lagWarned)
            {
                _lagWarned = true;
                host.Shell.Notify($"Main at {perf.Tps:0.0} TPS", $"{perf.Mspt:0} ms per tick", GlyphWarning, GlowColor.Red, TimeSpan.FromSeconds(7));
            }
            else if (perf.Tps >= 18)
            {
                _lagWarned = false;
            }
        }
    }

    /// <summary>One notice per KOTH / restart, when it comes within its warning time.</summary>
    private void Warn(IPluginHost host, Snapshot s, DateTimeOffset now)
    {
        if (s.Info?.Server is not { Online: true })
        {
            return;
        }

        if (_options.NotifyKoth && s.Koth - now <= KothWarning && _kothWarned != s.Koth)
        {
            _kothWarned = s.Koth;
            host.Shell.Notify($"KOTH in {Format.Until(s.Koth - now)}", "/warp koth", GlyphFlag, Brand, TimeSpan.FromSeconds(6));
        }

        if (_options.NotifyRestart && s.Restart - now <= RestartWarning && _restartWarned != s.Restart)
        {
            _restartWarned = s.Restart;
            host.Shell.Notify($"Server restart in {Format.Until(s.Restart - now)}", "Back after a few minutes", GlyphRestart, GlowColor.Amber, TimeSpan.FromSeconds(6));
        }
    }

    private PluginPage BuildPage(IPluginHost host, Snapshot s, DateTimeOffset now)
    {
        ServerPart? server = s.Info?.Server;
        SalePart? sale = s.Info?.Sale is { } x && x.Ends > now ? x : null;

        List<PluginStat> stats =
        [
            new()
            {
                Label = "Players",
                Value = server is null ? "…" : server.Online ? server.Players.ToString("N0") : "Down",
                Detail = server is { Online: true } ? "online now" : null,
                Color = server is { Online: false } ? GlowColor.Red : Online,
            },
            new() { Label = "Next KOTH", Value = Format.Until(s.Koth - now), Detail = Format.LocalTime(s.Koth, now) },
            new() { Label = "Restart", Value = Format.Until(s.Restart - now), Detail = $"{Format.LocalTime(s.Restart, now)}, daily" },
        ];
        if (sale is not null)
        {
            stats.Add(new() { Label = "Store sale", Value = $"{sale.Percent}% off", Detail = $"ends in {Format.Until(sale.Ends - now)}", Color = Brand });
        }

        PurchaseFeed? feed = _purchases?.Feed;
        if (feed is not null)
        {
            stats.Add(new() { Label = "Store today", Value = PurchaseAlerts.Money(feed.Today?.Cents ?? 0), Detail = Count(feed.Today?.Count ?? 0, "purchase"), Color = Brand });
            if (feed.Month is { } month)
            {
                stats.Add(new()
                {
                    Label = "This month",
                    Value = PurchaseAlerts.Money(month.Cents),
                    Detail = month.GoalCents > 0 ? $"of {PurchaseAlerts.Money(month.GoalCents)} goal" : Count(month.Count, "purchase"),
                    Progress = month.GoalCents > 0 ? Math.Min(1, month.Cents / (double)month.GoalCents) : null,
                    Color = Brand,
                });
            }
        }

        List<PluginBlock> blocks = [];
        if (s.Error is not null)
        {
            blocks.Add(new PluginText { Text = s.Error, Style = PluginTextStyle.Muted });
        }

        if (_purchases?.Problem is { } purchaseProblem)
        {
            blocks.Add(new PluginText { Text = purchaseProblem, Color = GlowColor.Amber });
        }

        if (feed is { Orders.Count: > 0 })
        {
            blocks.Add(new PluginText { Text = "Latest purchases", Style = PluginTextStyle.Heading });
            blocks.Add(new PluginTable
            {
                Columns = ["When", "Who", "What", "Paid"],
                Rows = [.. feed.Orders.Take(10).Select(o => (IReadOnlyList<string>)[Format.Ago(o.CompletedAt, now), o.Buyer, o.What, o.AmountText])],
            });
        }

        IReadOnlyList<ServiceState> services = s.Info?.Health?.Services ?? [];
        if (services.Count > 0)
        {
            blocks.Add(new PluginText { Text = "Servers", Style = PluginTextStyle.Heading });
            foreach (ServiceState svc in services)
            {
                blocks.Add(new PluginValueRow
                {
                    Label = svc.Name,
                    Value = svc.State switch { "up" => "Up", "down" => "Down", "maintenance" => "Maintenance", "pending" => "Checking", _ => "Unknown" },
                    Color = svc.State switch { "up" => Online, "down" => GlowColor.Red, _ => GlowColor.Amber },
                });
            }
        }

        IReadOnlyList<NewsPost> news = s.Info?.News ?? [];
        if (news.Count > 0)
        {
            blocks.Add(new PluginText { Text = "News", Style = PluginTextStyle.Heading });
            blocks.Add(new PluginChoices
            {
                Choices = [.. news.Select(p => new PluginChoice
                {
                    Label = p.Title,
                    Value = Format.Ago(p.Date, now),
                    Detail = p.Preview,
                    Clicked = () => OpenUrl(p.Url),
                })],
            });
        }

        blocks.Add(new PluginText { Text = "Join", Style = PluginTextStyle.Heading });
        blocks.Add(new PluginValueRow { Label = "Java", Value = s.Links.Java });
        blocks.Add(new PluginValueRow { Label = "Bedrock", Value = s.Links.Bedrock });
        blocks.Add(new PluginButtons
        {
            Actions =
            [
                new PluginAction { Label = "Copy Java IP", Clicked = () => Copy(s.Links.Java, "Java address copied") },
                new PluginAction { Label = "Copy Bedrock IP", Clicked = () => Copy(s.Links.Bedrock, "Bedrock address copied") },
            ],
        });

        string status = s.LastOk is { } ok ? $"Updated {Format.Ago(ok, now)}" : s.Error is null ? "Loading…" : "Offline";
        return new PluginPage
        {
            Id = PageId,
            Title = "UnstableMC",
            Status = status,
            Stats = stats,
            Blocks = blocks,
            Actions =
            [
                new PluginAction { Label = "Store", Color = sale is null ? null : Brand, Hint = s.Links.Store, Clicked = () => OpenUrl(sale?.Url ?? s.Links.Store) },
                new PluginAction { Label = "Vote", Hint = s.Links.Vote, Clicked = () => OpenUrl(s.Links.Vote) },
                new PluginAction { Label = "Discord", Hint = s.Links.Discord, Clicked = () => OpenUrl(s.Links.Discord) },
                new PluginAction { Label = "Website", Hint = s.Links.Site, Clicked = () => OpenUrl(s.Links.Site) },
                new PluginAction { Label = "Test alert", Hint = "Plays the purchase alert for a pretend purchase", Clicked = () => _purchases?.Test() },
            ],
        };
    }

    private void RenderWidgets() => Guard(() => RenderWidgets(Take(), DateTimeOffset.Now));

    private void RenderWidgets(Snapshot s, DateTimeOffset now)
    {
        IPluginHost? host = _host;
        if (host is null)
        {
            return;
        }

        ServerPart? server = s.Info?.Server;
        List<PluginBlock> blocks =
        [
            new PluginValueRow
            {
                Label = "Players",
                Value = server is null ? "…" : server.Online ? server.Players.ToString("N0") : "Down",
                Color = server is { Online: false } ? GlowColor.Red : Online,
            },
            new PluginValueRow { Label = "Next KOTH", Value = $"{Format.Until(s.Koth - now)} ({Format.LocalTime(s.Koth, now)})" },
            new PluginValueRow { Label = "Restart", Value = Format.LocalTime(s.Restart, now) },
        ];
        if (s.Info?.Sale is { } sale && sale.Ends > now)
        {
            blocks.Add(new PluginValueRow { Label = sale.Name, Value = $"{sale.Percent}% off", Color = Brand });
        }

        IReadOnlyList<string> down = s.Info?.Health?.Down ?? [];
        if (down.Count > 0)
        {
            blocks.Add(new PluginValueRow { Label = "Down", Value = string.Join(", ", down), Color = GlowColor.Red });
        }

        if (s.Info?.News.FirstOrDefault() is { } latest)
        {
            blocks.Add(new PluginText { Text = latest.Title, Style = PluginTextStyle.Muted });
        }

        foreach (PluginWidget widget in host.Widgets.Placed)
        {
            host.Widgets.Show(widget.Id, _widgetView is not null
                ? new PluginWidgetContent { Title = "", View = _widgetView }
                : new PluginWidgetContent { Title = "UnstableMC", Blocks = blocks, Clicked = () => host.Pages.Open(PageId) });
        }

        if (_widgetView is not null)
        {
            PushModel(_model ?? BuildModel(s, now));
        }
    }

    private void RegisterPalette(IPluginHost host)
    {
        void Entry(string id, string title, string keywords, string glyph, Action invoke) =>
            host.Palette.Set(new PluginPaletteEntry { Id = id, Title = title, Keywords = keywords, Glyph = glyph, Detail = "UnstableMC", Invoke = invoke });

        Entry("open", "UnstableMC", "server players koth restart news", GlyphPeople, () => host.Pages.Open(PageId));
        Entry("copy-java", "Copy UnstableMC Java IP", "address join play", GlyphCopy, () => Copy(Take().Links.Java, "Java address copied"));
        Entry("copy-bedrock", "Copy UnstableMC Bedrock IP", "address join pe", GlyphCopy, () => Copy(Take().Links.Bedrock, "Bedrock address copied"));
        Entry("store", "UnstableMC store", "buy rank keys sale", GlyphTag, () => OpenUrl(Take().Links.Store));
        Entry("vote", "Vote for UnstableMC", "vote keys", GlyphGlobe, () => OpenUrl(Take().Links.Vote));
        Entry("discord", "UnstableMC Discord", "chat support", GlyphGlobe, () => OpenUrl(Take().Links.Discord));
        Entry("test-purchase", "Test UnstableMC purchase alert", "animation sale buy", "\uE7BF", () => _purchases?.Test());
        Entry("status", "UnstableMC server status", "uptime down", GlyphInfo, () => OpenUrl(Take().Links.Status));
    }

    // ---- The drawn tab and widget ---------------------------------------------------------------

    private DashboardModel BuildModel(Snapshot s, DateTimeOffset now)
    {
        ServerInfo? info = s.Info;
        PurchaseFeed? feed = _purchases?.Feed;
        SalePart? sale = info?.Sale is { } x && x.Ends > now ? x : null;
        DashStore? store = null;
        if (feed is not null)
        {
            long goal = feed.Month?.GoalCents ?? 0;
            store = new DashStore(
                PurchaseAlerts.Money(feed.Today?.Cents ?? 0),
                feed.Today?.Count ?? 0,
                PurchaseAlerts.Money(feed.Month?.Cents ?? 0),
                PurchaseAlerts.Money(goal),
                goal > 0 ? (feed.Month?.Cents ?? 0) / (double)goal : 0,
                [.. feed.Orders.Select(o => new DashPurchase(o.Buyer, o.What, o.AmountText, Format.Ago(o.CompletedAt, now), o.Head))]);
        }

        return new DashboardModel
        {
            Online = info?.Server?.Online,
            Players = info?.Server?.Players ?? 0,
            Series = info?.Activity?.Series ?? [],
            Peak24h = info?.Activity?.Peak24h ?? 0,
            TodayPlayers = info?.Activity?.Today?.Players ?? 0,
            NewToday = info?.Activity?.Today?.New ?? 0,
            TotalPlayers = info?.Activity?.Total ?? 0,
            KothIn = Format.Until(s.Koth - now),
            KothAt = Format.LocalTime(s.Koth, now),
            RestartIn = Format.Until(s.Restart - now),
            RestartAt = Format.LocalTime(s.Restart, now),
            Sale = sale,
            SaleLeft = sale is null ? null : Format.Until(sale.Ends - now),
            Services = info?.Health?.Services ?? [],
            News = [.. (info?.News ?? []).Select(n => new DashNews(n.Title, Format.Ago(n.Date, now), n.Preview, n.Url))],
            Boards = [.. (info?.Leaderboards ?? []).Select(b => new DashBoard(b.Name, [.. b.Top.Select(t => new DashRow(t.Name, t.Value, t.Head))]))],
            OnlineNow = [.. (feed?.Online ?? []).Select(p => new DashHead(p.Name, p.Head))],
            Store = store,
            Owner = OwnerTiles(feed),
            Java = s.Links.Java,
            Bedrock = s.Links.Bedrock,
            Problem = s.Error ?? _purchases?.Problem,
        };
    }

    private static IReadOnlyList<DashTile> OwnerTiles(PurchaseFeed? feed)
    {
        if (feed is null)
        {
            return [];
        }

        List<DashTile> tiles = [];
        if (feed.Perf is { } p)
        {
            bool bad = !p.Running || p.Tps < 18;
            tiles.Add(new DashTile("Main", p.Running ? $"{p.Tps:0.#} TPS" : "Stopped", $"{p.Mspt:0.0} ms worst · {p.Regions} regions", bad ? "bad" : "good"));
            tiles.Add(new DashTile("Main CPU / RAM", $"{p.MainCpu:0}%", $"{Gb(p.MainMem)} of {Gb(p.MainMemMax)} GB · box CPU {p.HostCpu:0}%", null));
        }

        if (feed.Moderation is { } m)
        {
            int waiting = m.ReportsOpen + m.ReportsClaimed;
            tiles.Add(new DashTile("Reports waiting", waiting.ToString("N0"), $"{m.ReportsOpen} open · {m.ReportsClaimed} claimed · {m.AppealsOpen} appeals", waiting > 0 ? "warn" : null));
        }

        tiles.Add(new DashTile("Staff online", feed.StaffOnline.Count.ToString(), feed.StaffOnline.Count == 0 ? "nobody on" : string.Join(", ", feed.StaffOnline.Select(n => n.TrimStart('.'))), feed.StaffOnline.Count == 0 ? "warn" : null));
        return tiles;
    }

    private static string Gb(long bytes) => (bytes / 1_073_741_824.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CreateViews(IPluginHost host)
    {
        var actions = new DashActions(
            OpenUrl,
            text => Copy(text, "Address copied"),
            () => _purchases?.Test(),
            () => host.Pages.Open(PageId));
        _pageView = () =>
        {
            var view = new DashboardView(actions, compact: false);
            _pageDash = view;
            if (_model is not null)
            {
                view.Apply(_model);
            }

            return view.Element;
        };
        _pillView = () =>
        {
            var view = new PillView();
            _pillDash = view;
            if (_pillModel is not null)
            {
                view.Apply(_pillModel);
            }

            return view.Element;
        };
        _widgetView = () =>
        {
            var view = new DashboardView(actions, compact: true);
            _widgetDash = view;
            if (_model is not null)
            {
                view.Apply(_model);
            }

            return view.Element;
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PushPill(PillModel model)
    {
        if (!OperatingSystem.IsWindows() || _pillDash is not PillView view)
        {
            return;
        }

        view.Element.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                view.Apply(model);
            }
            catch (Exception e)
            {
                _host?.Log.Error("Could not draw the pill.", e);
            }
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PushModel(DashboardModel model)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (object? dash in new[] { _pageDash, _widgetDash })
        {
            if (dash is DashboardView view)
            {
                view.Element.Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        view.Apply(model);
                    }
                    catch (Exception e)
                    {
                        _host?.Log.Error("Could not draw the UnstableMC view.", e);
                    }
                });
            }
        }
    }

    // ---- Small helpers --------------------------------------------------------------------------

    private static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>Opens a web page in the default browser. Only https links from the plugin or the site.</summary>
    private void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            _host?.Log.Warn($"Not opening {url}: not an https link.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _host?.Log.Error($"Could not open {uri}.", e);
        }
    }

    /// <summary>Puts text on the clipboard with Windows' own clip.exe, which needs no UI thread.</summary>
    private void Copy(string text, string done)
    {
        try
        {
            using var clip = Process.Start(new ProcessStartInfo("clip.exe")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (clip is null)
            {
                return;
            }

            clip.StandardInput.Write(text);
            clip.StandardInput.Close();
            clip.WaitForExit(3000);
            _host?.Shell.Notify(done, text, GlyphCopy, Brand, TimeSpan.FromSeconds(3));
        }
        catch (Exception e)
        {
            _host?.Log.Error("Could not copy to the clipboard.", e);
        }
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _host?.Log.Error("Update failed.", e);
        }
    }
}
