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
    public bool NotifyNews { get; init; } = true;
    public bool NotifyKoth { get; init; }
    public bool NotifyRestart { get; init; } = true;
    public int PollSeconds { get; init; } = 60;

    public static PluginOptions Load(IPluginSettings settings)
    {
        var d = new PluginOptions();
        var o = new PluginOptions
        {
            ShowPlayers = settings.Get("showPlayers", d.ShowPlayers),
            ShowKoth = settings.Get("showKoth", d.ShowKoth),
            RestartHours = (int)Math.Clamp(settings.Get("restartHours", (double)d.RestartHours), 0, 24),
            ShowSale = settings.Get("showSale", d.ShowSale),
            NotifyNews = settings.Get("notifyNews", d.NotifyNews),
            NotifyKoth = settings.Get("notifyKoth", d.NotifyKoth),
            NotifyRestart = settings.Get("notifyRestart", d.NotifyRestart),
            PollSeconds = (int)Math.Clamp(settings.Get("pollSeconds", (double)d.PollSeconds), 30, 600),
        };

        // Written back so settings.json lists every option with its value.
        settings.Set("showPlayers", o.ShowPlayers);
        settings.Set("showKoth", o.ShowKoth);
        settings.Set("restartHours", o.RestartHours);
        settings.Set("showSale", o.ShowSale);
        settings.Set("notifyNews", o.NotifyNews);
        settings.Set("notifyKoth", o.NotifyKoth);
        settings.Set("notifyRestart", o.NotifyRestart);
        settings.Set("pollSeconds", o.PollSeconds);
        return o;
    }
}
