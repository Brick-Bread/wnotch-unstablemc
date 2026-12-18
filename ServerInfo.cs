using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace UnstableMcNotch;

/// <summary>What https://unstablemc.gg/api/notch.json returns. Every part may be missing; the plugin copes.</summary>
internal sealed record ServerInfo
{
    public DateTimeOffset CheckedAt { get; init; }
    public ServerPart? Server { get; init; }
    public HealthPart? Health { get; init; }
    public SchedulePart? Schedule { get; init; }
    public SalePart? Sale { get; init; }
    public IReadOnlyList<NewsPost> News { get; init; } = [];
    public ActivityPart? Activity { get; init; }
    public IReadOnlyList<BoardPart> Leaderboards { get; init; } = [];
    public LinksPart? Links { get; init; }
}

internal sealed record ActivityPart
{
    public IReadOnlyList<double> Series { get; init; } = [];
    public int Peak24h { get; init; }
    public TodayPart? Today { get; init; }
    public int Total { get; init; }
}

internal sealed record TodayPart
{
    public int Players { get; init; }
    public int New { get; init; }
}

internal sealed record BoardPart
{
    public string Name { get; init; } = "";
    public IReadOnlyList<BoardEntry> Top { get; init; } = [];
}

internal sealed record BoardEntry
{
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    public string? Head { get; init; }
}

internal sealed record ServerPart
{
    public bool Online { get; init; }
    public int Players { get; init; }
    public int Java { get; init; }
    public int Bedrock { get; init; }
    public int Max { get; init; }
}

internal sealed record HealthPart
{
    public bool Available { get; init; }
    public string? Overall { get; init; }
    public IReadOnlyList<string> Down { get; init; } = [];
    public IReadOnlyList<ServiceState> Services { get; init; } = [];
}

internal sealed record ServiceState
{
    public string Name { get; init; } = "";
    public string? Group { get; init; }
    public string? State { get; init; }
}

internal sealed record SchedulePart
{
    public DateTimeOffset? Restart { get; init; }
    public DateTimeOffset? Koth { get; init; }
}

internal sealed record SalePart
{
    public string Name { get; init; } = "";
    public int Percent { get; init; }
    public DateTimeOffset Ends { get; init; }
    public string? Url { get; init; }
}

internal sealed record NewsPost
{
    public string Title { get; init; } = "";
    public string Url { get; init; } = "";
    public DateTimeOffset Date { get; init; }
    public string? Preview { get; init; }
    public DateTimeOffset? StartsAt { get; init; }
}

internal sealed record LinksPart
{
    public string Java { get; init; } = Fallback.Java;
    public string Bedrock { get; init; } = Fallback.Bedrock;
    public string Site { get; init; } = Fallback.Site;
    public string Status { get; init; } = Fallback.Site + "/status";
    public string News { get; init; } = Fallback.Site + "/news";
    public string Vote { get; init; } = Fallback.Site + "/vote";
    public string Rules { get; init; } = Fallback.Site + "/rules";
    public string Discord { get; init; } = Fallback.Discord;
    public string Store { get; init; } = Fallback.Store;
}

/// <summary>Used until the first answer arrives, and if the site leaves something out.</summary>
internal static class Fallback
{
    public const string Java = "play.unstablemc.gg";
    public const string Bedrock = "bedrock.unstablemc.gg:19132";
    public const string Site = "https://unstablemc.gg";
    public const string Discord = "https://discord.gg/joinunstable";
    public const string Store = "https://unstablesmp.paynow.store/";
}

internal sealed class ServerInfoClient : IDisposable
{
    public const string Endpoint = "https://unstablemc.gg/api/notch.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public ServerInfoClient(string version)
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"wnotch-unstablemc/{version}");
    }

    public async Task<ServerInfo> GetAsync(CancellationToken cancel) =>
        await _http.GetFromJsonAsync<ServerInfo>(Endpoint, Json, cancel).ConfigureAwait(false)
            ?? throw new InvalidDataException("The site sent an empty answer.");

    public void Dispose() => _http.Dispose();
}
