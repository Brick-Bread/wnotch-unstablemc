using System.Security.Cryptography;
using System.Text;
using Notch.Core.Plugins;

namespace UnstableMcNotch;

/// <summary>The options listed in plugin.json, read from settings.json with their defaults.</summary>
internal sealed record PluginOptions
{
    public bool ShowPlayers { get; init; } = true;
    public bool ShowKoth { get; init; } = true;

    /// <summary>How long before the daily restart it shows in the pill; 0 never, 24 always.</summary>
    public int RestartHours { get; init; } = 3;

    public bool ShowSale { get; init; } = true;

    /// <summary>"Owner": server health, money and staff work in the pill (needs the key). "Players": KOTH, restart, sale.</summary>
    public string PillMode { get; init; } = "Owner";

    /// <summary>"Drawn": owner facts drawn as one wide strip in the pill. "Glance row": Notch's own glance items.</summary>
    public string ClosedPill { get; init; } = "Drawn";

    /// <summary>Segments in Notch's info strip, which stay beside music, timers and the rest.</summary>
    public bool InfoStrip { get; init; } = true;

    /// <summary>Notch's own plain style for the tab and widget instead of the drawn UnstableMC look.</summary>
    public bool ClassicLook { get; init; }
    public bool NotifyNews { get; init; } = true;
    public bool NotifyKoth { get; init; }
    public bool NotifyRestart { get; init; } = true;
    public int PollSeconds { get; init; } = 60;

    /// <summary>The key for purchase alerts; null when none is set (alerts off).</summary>
    public string? PurchaseKey { get; init; }

    /// <summary>Why a key that was set cannot be used; null otherwise.</summary>
    public string? PurchaseKeyProblem { get; init; }

    public string Animation { get; init; } = "Orbital";

    /// <summary>In cents; 0 treats every purchase the same.</summary>
    public long BigPurchaseCents { get; init; } = 2000;

    public static PluginOptions Load(IPluginSettings settings, IPluginLog log)
    {
        var d = new PluginOptions();
        var o = new PluginOptions
        {
            ShowPlayers = settings.Get("showPlayers", d.ShowPlayers),
            ShowKoth = settings.Get("showKoth", d.ShowKoth),
            RestartHours = (int)Math.Clamp(settings.Get("restartHours", (double)d.RestartHours), 0, 24),
            ShowSale = settings.Get("showSale", d.ShowSale),
            PillMode = settings.Get("pillMode", d.PillMode) == "Players" ? "Players" : "Owner",
            ClosedPill = settings.Get("closedPill", d.ClosedPill) == "Glance row" ? "Glance row" : "Drawn",
            InfoStrip = settings.Get("infoStrip", d.InfoStrip),
            ClassicLook = settings.Get("classicLook", d.ClassicLook),
            NotifyNews = settings.Get("notifyNews", d.NotifyNews),
            NotifyKoth = settings.Get("notifyKoth", d.NotifyKoth),
            NotifyRestart = settings.Get("notifyRestart", d.NotifyRestart),
            PollSeconds = (int)Math.Clamp(settings.Get("pollSeconds", (double)d.PollSeconds), 30, 600),
            PurchaseKey = ReadKey(settings, log, out string? problem),
            PurchaseKeyProblem = problem,
            Animation = settings.Get("animation", d.Animation) ?? d.Animation,
            BigPurchaseCents = (long)Math.Round(Math.Clamp(settings.Get("bigPurchase", 20.0), 0, 100000) * 100),
        };

        // Written back so settings.json lists every option with its value.
        settings.Set("showPlayers", o.ShowPlayers);
        settings.Set("showKoth", o.ShowKoth);
        settings.Set("restartHours", o.RestartHours);
        settings.Set("showSale", o.ShowSale);
        settings.Set("pillMode", o.PillMode);
        settings.Set("closedPill", o.ClosedPill);
        settings.Set("infoStrip", o.InfoStrip);
        settings.Set("classicLook", o.ClassicLook);
        settings.Set("notifyNews", o.NotifyNews);
        settings.Set("notifyKoth", o.NotifyKoth);
        settings.Set("notifyRestart", o.NotifyRestart);
        settings.Set("pollSeconds", o.PollSeconds);
        settings.Set("animation", o.Animation);
        settings.Set("bigPurchase", o.BigPurchaseCents / 100.0);
        return o;
    }

    private const string KeyKey = "purchaseKey";
    private const string KeyProtectedKey = "purchaseKeyProtected";
    private static readonly byte[] Entropy = "brick-bread.unstablemc"u8.ToArray();

    /// <summary>
    /// Takes a key typed into Settings, encrypts it for this Windows account and clears the plain copy,
    /// so settings.json never holds it in the clear for longer than one start.
    /// </summary>
    private static string? ReadKey(IPluginSettings settings, IPluginLog log, out string? problem)
    {
        problem = null;
        string typed = settings.Get(KeyKey, "").Trim();
        if (typed.Length > 0)
        {
            if (OperatingSystem.IsWindows())
            {
                settings.Set(KeyProtectedKey, Protect(typed));
                settings.Set(KeyKey, "");
                log.Info("Encrypted the purchase alert key.");
            }

            return typed;
        }

        string stored = settings.Get(KeyProtectedKey, "");
        if (stored.Length == 0 || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return Unprotect(stored);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            problem = "The saved purchase alert key cannot be read here. Enter it again in Notch Settings.";
            log.Warn("The stored purchase alert key could not be decrypted.");
            return null;
        }
    }

    // Separate, so nothing on the plain path needs the Windows-only encryption library.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static string Protect(string value) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static string Unprotect(string value) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));
}
