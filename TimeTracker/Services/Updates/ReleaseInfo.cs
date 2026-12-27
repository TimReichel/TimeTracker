using System.Text.Json;

namespace TimeTracker.Services.Updates;

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size);

/// <summary>The parts of a GitHub release (GET /repos/{owner}/{repo}/releases/latest) the updater needs.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The ZIP built by the release workflow: TimeTracker-{x.y.z}-win-x64.zip.</summary>
    public ReleaseAsset? Package => Find($"TimeTracker-{Version.ToString(3)}-win-x64.zip");

    /// <summary>The SHA-256 checksum of <see cref="Package"/> ("{hex}  {file name}").</summary>
    public ReleaseAsset? Checksum => Package is { } package ? Find(package.Name + ".sha256") : null;

    public bool IsNewerThan(Version current) => Version > Normalize(current);

    private ReleaseAsset? Find(string name) =>
        Assets.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Parses the API response; null for drafts, prereleases and tags that are not a version.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease"))
            return null;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (TryParseVersion(tag) is not { } version)
            return null;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in list.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url))
                    assets.Add(new ReleaseAsset(name, url, size));
            }
        }

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
        return new ReleaseInfo(version, tag!, page, assets);
    }

    /// <summary>"v2.5.0", "2.5", "v2.5.0+abc" or "2.5.0-beta" -> 2.5.0; anything else -> null.</summary>
    public static Version? TryParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        var text = tag.Trim().TrimStart('v', 'V');
        var cut = text.IndexOfAny(['+', '-', ' ']);
        if (cut >= 0)
            text = text[..cut];
        return Version.TryParse(text, out var version) ? Normalize(version) : null;
    }

    /// <summary>Major.Minor.Build (missing build = 0), so 2.5 and 2.5.0.0 compare equal to 2.5.0.</summary>
    public static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
