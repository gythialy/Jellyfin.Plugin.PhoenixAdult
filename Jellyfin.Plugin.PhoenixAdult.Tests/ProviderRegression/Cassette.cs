using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.PhoenixAdult.Tests.ProviderRegression;

/// <summary>
/// One recorded HTTP exchange: the request URL and the response the handler returned.
/// </summary>
public sealed class CassetteEntry
{
    /// <summary>Absolute request URI.</summary>
    public string Url { get; init; } = string.Empty;

    /// <summary>HTTP status code.</summary>
    public int Status { get; init; }

    /// <summary>Response content type, header value verbatim.</summary>
    public string? ContentType { get; init; }

    /// <summary>Response headers that change control flow (Location for redirects, Set-Cookie for sessions).</summary>
    public Dictionary<string, string[]> Headers { get; init; } = new();

    /// <summary>Decoded response body.</summary>
    public string Body { get; init; } = string.Empty;
}

/// <summary>
/// A recorded run of one provider regression case: every HTTP response plus the observable
/// outcome of Search / Update / GetImages, so a replay can compare field by field.
/// </summary>
public sealed class Cassette
{
    /// <summary>Format version.</summary>
    public int Version { get; init; } = 1;

    /// <summary>Case id from ProviderCases.json.</summary>
    public string CaseId { get; init; } = string.Empty;

    /// <summary>When the recording was made (UTC).</summary>
    public DateTime RecordedAtUtc { get; init; }

    /// <summary>Recorded exchanges in request order.</summary>
    public List<CassetteEntry> Responses { get; init; } = new();

    /// <summary>Snapshot of the Search outcome.</summary>
    public List<SearchResultSnapshot>? Search { get; set; }

    /// <summary>Snapshot of the Update outcome.</summary>
    public MetadataSnapshot? Update { get; set; }

    /// <summary>Snapshot of the GetImages outcome.</summary>
    public List<ImageSnapshot>? Images { get; set; }
}

/// <summary>Stable projection of one RemoteSearchResult. Provider ids are "k=v" pairs in ordinal order.</summary>
public sealed record SearchResultSnapshot(
    string? Name,
    string? ImageUrl,
    DateTime? PremiereDate,
    int? ProductionYear,
    int? IndexNumber,
    int? IndexNumberEnd,
    string? SearchProviderName,
    string[] ProviderIds);

/// <summary>Stable projection of one PersonInfo.</summary>
public sealed record PersonSnapshot(string Name, string Type, string? Role);

/// <summary>Stable projection of a MetadataResult item.</summary>
public sealed record MetadataSnapshot(
    string? Name,
    string? OriginalTitle,
    string? Overview,
    DateTime? PremiereDate,
    int? ProductionYear,
    long? RunTimeTicks,
    float? CommunityRating,
    string? OfficialRating,
    string[] Genres,
    string[] Tags,
    string[] Studios,
    string? ExternalId,
    string[] ProviderIds,
    PersonSnapshot[] People);

/// <summary>Stable projection of one RemoteImageInfo.</summary>
public sealed record ImageSnapshot(string? Url, string Type, string? Language);

/// <summary>
/// Cassette files live next to the test class in ProviderRegression/Cassettes.
/// </summary>
public static class CassetteStore
{
    /// <summary>JSON options: indented, stable property order.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Directory holding the cassette files, in the repository so recordings survive a rebuild.</summary>
    public static string Directory { get; } = Path.Combine(TestPaths.RepoRoot, "Jellyfin.Plugin.PhoenixAdult.Tests", "ProviderRegression", "Cassettes");

    /// <summary>Path of the cassette for a case.</summary>
    public static string PathFor(string caseId) => Path.Combine(Directory, caseId + ".json");

    /// <summary>Load a cassette, or null when it was never recorded.</summary>
    public static Cassette? Load(string caseId)
    {
        var path = PathFor(caseId);
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<Cassette>(File.ReadAllText(path), Options);
    }

    /// <summary>Save a cassette.</summary>
    public static void Save(Cassette cassette)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathFor(cassette.CaseId), JsonSerializer.Serialize(cassette, Options));
    }

    /// <summary>Every recorded case id.</summary>
    public static IEnumerable<string> RecordedCaseIds()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return Array.Empty<string>();
        }

        return System.IO.Directory.GetFiles(Directory, "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .OrderBy(f => f, StringComparer.Ordinal);
    }
}
