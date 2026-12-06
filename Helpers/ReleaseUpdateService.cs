using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace ClipForge.Helpers;

internal sealed record AvailableRelease(Version Version, Uri Page, string Notes, long PackageBytes);

internal static class ReleaseUpdateService
{
    private const string Api = "https://api.github.com/repos/LordKenny/ESALTclip/releases/latest";
    private static readonly HttpClient Client = CreateClient();

    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(ReleaseUpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ESALTClip/" + CurrentVersion);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<AvailableRelease?> CheckAsync(CancellationToken cancellation)
    {
        using var response = await Client.GetAsync(Api, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;

        string? tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !tag.StartsWith("v", StringComparison.Ordinal) ||
            !Version.TryParse(tag[1..], out var version) || version.Build < 0 || version.Revision != -1 ||
            tag != "v" + version || version <= CurrentVersion) return null;

        // Only advertise releases containing the expected portable package and its checksum.
        long packageBytes = 0;
        bool checksum = false;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            string? name = asset.GetProperty("name").GetString();
            if (asset.GetProperty("size").GetInt64() <= 0) continue;
            if (name == "ESALTClip-win-x64.zip") packageBytes = asset.GetProperty("size").GetInt64();
            checksum |= name == "ESALTClip-win-x64.zip.sha256";
        }
        if (packageBytes <= 0 || packageBytes > PortableUpdateInstaller.MaxDownloadBytes || !checksum) return null;

        string notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
            ? body.GetString() ?? "" : "";
        if (notes.Length > 8000) notes = notes[..8000] + "…";
        // Construct a trusted, fixed-origin URL instead of launching arbitrary metadata URLs.
        return new AvailableRelease(version,
            new Uri("https://github.com/LordKenny/ESALTclip/releases/tag/" + tag), notes, packageBytes);
    }
}
