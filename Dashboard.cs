namespace UnstableMcNotch;

/// <summary>
/// Everything the drawn tab and widget show, as plain data. The plugin builds one each refresh; the
/// view (Windows only) draws it. Kept free of WPF types so the rest of the plugin runs anywhere.
/// </summary>
internal sealed record DashboardModel
{
    public bool? Online { get; init; }
    public int Players { get; init; }
    public IReadOnlyList<double> Series { get; init; } = [];
    public int Peak24h { get; init; }
    public int TodayPlayers { get; init; }
    public int NewToday { get; init; }
    public int TotalPlayers { get; init; }
    public string KothIn { get; init; } = "";
    public string KothAt { get; init; } = "";
    public string RestartIn { get; init; } = "";
    public string RestartAt { get; init; } = "";
    public SalePart? Sale { get; init; }
    public string? SaleLeft { get; init; }
    public IReadOnlyList<ServiceState> Services { get; init; } = [];
    public IReadOnlyList<DashNews> News { get; init; } = [];
    public IReadOnlyList<DashBoard> Boards { get; init; } = [];
    public IReadOnlyList<DashHead> OnlineNow { get; init; } = [];
    public DashStore? Store { get; init; }

    /// <summary>Owner tiles (main's health, reports, staff); empty without the key.</summary>
    public IReadOnlyList<DashTile> Owner { get; init; } = [];
    public string Java { get; init; } = Fallback.Java;
    public string Bedrock { get; init; } = Fallback.Bedrock;
    public string Status { get; init; } = "";
    public string? Problem { get; init; }
}

/// <summary>Tone: "good", "warn", "bad" or null for plain.</summary>
internal sealed record DashTile(string Label, string Value, string Detail, string? Tone);

internal sealed record DashNews(string Title, string Ago, string? Preview, string Url);

internal sealed record DashBoard(string Name, IReadOnlyList<DashRow> Top);

internal sealed record DashRow(string Name, string Value, string? Head);

internal sealed record DashHead(string Name, string? Head);

internal sealed record DashStore(string Today, int TodayCount, string Month, string Goal, double GoalShare, IReadOnlyList<DashPurchase> Latest);

internal sealed record DashPurchase(string Buyer, string What, string Paid, string Ago, string? Head);

/// <summary>What the view can ask the plugin to do.</summary>
internal sealed record DashActions(Action<string> OpenUrl, Action<string> Copy, Action TestAlert, Action OpenPage);
