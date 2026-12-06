using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ClipForge.Helpers;

internal sealed record PreparedUpdate(Version Version, string Executable);

internal static class PortableUpdateInstaller
{
    internal const long MaxDownloadBytes = 512L * 1024 * 1024;
    private const long MaxExtractBytes = 2L * 1024 * 1024 * 1024;
    private const string Exe = "ESALTClip.exe";
    private const string Marker = "ESALTClip.portable";
    private static readonly string Root = ResolveUpdateRoot(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string ResolveUpdateRoot(string currentDirectory, string localAppData)
    {
        string portable = Path.Combine(localAppData, "ESALTClip");
        try
        {
            string install = Path.Combine(localAppData, "Programs", "ESALT Clip");
            string updates = Path.Combine(install, "Updates");
            string marker = Path.Combine(install, "ESALTClip.installed");
            if (!Directory.Exists(install) || IsReparse(install) ||
                !File.Exists(marker) || IsReparse(marker) ||
                new FileInfo(marker).Length > 128 ||
                File.ReadAllText(marker).Trim() != "ESALT installed v1") return portable;
            if (Directory.Exists(updates) && IsReparse(updates)) return portable;
            string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
            string versions = Path.Combine(updates, "Versions");
            if (string.Equals(current, install, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(Path.GetDirectoryName(current), versions, StringComparison.OrdinalIgnoreCase) &&
                 ManagedVersion(Path.GetFileName(current), out _) &&
                 (!Directory.Exists(versions) || !IsReparse(versions)))) return updates;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        return portable;
    }
    private static readonly string Versions = Path.Combine(Root, "Versions");
    private static readonly string Active = Path.Combine(Root, "active-version.txt");
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static bool IsPackaged => ValidateDirectory(AppContext.BaseDirectory, ReleaseUpdateService.CurrentVersion);

    private static bool IsReparse(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void EnsureNormalDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (IsReparse(path)) throw new IOException("Dossier de mise à jour redirigé.");
    }

    private static bool ValidateDirectory(string folder, Version version)
    {
        try
        {
            string marker = Path.Combine(folder, Marker);
            string exe = Path.Combine(folder, Exe);
            string dll = Path.Combine(folder, "ESALTClip.dll");
            if (!Directory.Exists(folder) || IsReparse(folder) ||
                !File.Exists(marker) || !File.Exists(exe) || !File.Exists(dll) ||
                IsReparse(marker) || IsReparse(exe) || IsReparse(dll) ||
                new FileInfo(marker).Length > 128 ||
                File.ReadAllText(marker).Trim() != version.ToString()) return false;
            var actual = AssemblyName.GetAssemblyName(dll).Version;
            return actual is not null && actual.Major == version.Major &&
                actual.Minor == version.Minor && actual.Build == version.Build;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return false; }
    }

    private static bool TryManagedFolder(string name, out Version version, out string folder)
    {
        version = new Version(0, 0, 0);
        folder = "";
        var match = Regex.Match(name, @"^v([0-9]+\.[0-9]+\.[0-9]+)-[a-f0-9]{32}$");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var parsed) ||
            parsed.ToString() != match.Groups[1].Value) return false;
        version = parsed;
        folder = Path.Combine(Versions, name);
        return true;
    }

    internal static bool ValidatePrepared(PreparedUpdate update)
    {
        try
        {
            if (!Directory.Exists(Root) || !Directory.Exists(Versions) ||
                IsReparse(Root) || IsReparse(Versions)) return false;
            string folder = Path.GetDirectoryName(update.Executable)!;
            if (!TryManagedFolder(Path.GetFileName(folder), out var version, out var expected)) return false;
            return version == update.Version && version > ReleaseUpdateService.CurrentVersion &&
                string.Equals(Path.GetFullPath(update.Executable), Path.Combine(expected, Exe), StringComparison.OrdinalIgnoreCase) &&
                ValidateDirectory(expected, version);
        }
        catch (Exception ex) { Debug.WriteLine(ex); return false; }
    }

    internal static bool TryGetNewerActive(out string? executable)
    {
        executable = null;
        try
        {
            if (!IsPackaged || !Directory.Exists(Root) || !Directory.Exists(Versions) ||
                IsReparse(Root) || IsReparse(Versions) ||
                !File.Exists(Active) || IsReparse(Active) || new FileInfo(Active).Length > 128) return false;
            string name = File.ReadAllText(Active).Trim();
            if (!TryManagedFolder(name, out var version, out var folder) || version <= ReleaseUpdateService.CurrentVersion ||
                !ValidateDirectory(folder, version)) return false;
            executable = Path.Combine(folder, Exe);
            return true;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return false; }
    }

    internal static void TryActivateCurrent(bool rollback)
    {
        try
        {
            if (!IsPackaged) return;
            string current = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (!TryManagedFolder(Path.GetFileName(current), out var version, out var folder) ||
                version != ReleaseUpdateService.CurrentVersion ||
                !string.Equals(current, folder, StringComparison.OrdinalIgnoreCase))
            {
                if (rollback) TryClearActive();
                return;
            }
            EnsureNormalDirectory(Root);
            EnsureNormalDirectory(Versions);
            string temp = Path.Combine(Root, "active-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, Path.GetFileName(current));
                File.Move(temp, Active, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    internal static void TryClearActive()
    {
        try
        {
            if (Directory.Exists(Root) && !IsReparse(Root) && File.Exists(Active))
                File.Delete(Active);
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    internal static void TryPruneOldVersions()
    {
        try { PruneOldVersions(Root, AppContext.BaseDirectory, ReleaseUpdateService.CurrentVersion); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    // Only prune older valid managed installations after the new version is active.
    // Original portable folders, source trees, settings and clips are outside this scope.
    internal static int PruneOldVersions(string root, string currentDirectory, Version currentVersion)
    {
        string versions = Path.Combine(root, "Versions");
        string active = Path.Combine(root, "active-version.txt");
        string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        if (!Directory.Exists(root) || !Directory.Exists(versions) ||
            IsReparse(root) || IsReparse(versions) ||
            !string.Equals(Path.GetDirectoryName(current), versions, StringComparison.OrdinalIgnoreCase) ||
            !ValidateDirectory(current, currentVersion)) return 0;
        string currentName = Path.GetFileName(current);
        if (!ManagedVersion(currentName, out var actual) || actual != currentVersion) return 0;

        bool IsActive() => File.Exists(active) && !IsReparse(active) &&
            new FileInfo(active).Length <= 128 &&
            File.ReadAllText(active).Trim() == currentName;

        if (!IsActive()) return 0;
        var known = Inventory(current);
        if (known is null) return 0;
        int removed = 0;
        foreach (string candidate in Directory.EnumerateDirectories(versions))
        {
            try
            {
                if (!IsActive()) break;
                if (IsReparse(candidate) || !ManagedVersion(Path.GetFileName(candidate), out var version) ||
                    version >= currentVersion || !ValidateDirectory(candidate, version)) continue;
                var contents = Inventory(candidate);
                if (contents is null || !contents.IsSubsetOf(known)) continue;
                // Refuse to delete a folder with unexpected file names, reparse points,
                // or old-only dependencies. Locked files are retried on future launches.
                Directory.Delete(candidate, recursive: true);
                removed++;
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
        return removed;
    }

    private static bool ManagedVersion(string name, out Version version)
    {
        version = new Version(0, 0, 0);
        var match = Regex.Match(name, @"^v([0-9]+\.[0-9]+\.[0-9]+)-[a-f0-9]{32}$");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var parsed) ||
            parsed.ToString() != match.Groups[1].Value) return false;
        version = parsed;
        return true;
    }

    private static HashSet<string>? Inventory(string folder)
    {
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.TryPop(out var dir))
        {
            if (IsReparse(dir)) return null;
            foreach (var path in Directory.EnumerateFileSystemEntries(dir))
            {
                if (IsReparse(path)) return null;
                if (Directory.Exists(path)) pending.Push(path);
                else if (File.Exists(path)) entries.Add(Path.GetRelativePath(folder, path));
                else return null;
                if (entries.Count > 8192) return null;
            }
        }
        return entries;
    }

    private static bool AllowedUri(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Host == "github.com" || uri.Host == "release-assets.githubusercontent.com" ||
         uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com");

    private static async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        for (int i = 0; i < 6; i++)
        {
            if (!AllowedUri(uri)) throw new IOException("Adresse de téléchargement non autorisée.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("ESALTClip/" + ReleaseUpdateService.CurrentVersion);
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null) throw new IOException("Redirection invalide.");
                uri = new Uri(uri, location);
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException("Téléchargement GitHub indisponible : " + (int)status);
            }
            return response;
        }
        throw new IOException("Trop de redirections.");
    }

    internal static Task<PreparedUpdate> PrepareAsync(AvailableRelease release, IProgress<double> progress, CancellationToken token) =>
        PrepareCoreAsync(release, progress, token, AppContext.BaseDirectory, Root, GetAsync);

    // Explicit dependencies allow isolated tests against real published ZIPs without a public release.
    // The production entry point always uses the fixed GitHub HTTPS transport and per-user root.
    internal static async Task<PreparedUpdate> PrepareCoreAsync(AvailableRelease release, IProgress<double> progress,
        CancellationToken token, string sourceDirectory, string updateRoot,
        Func<Uri, CancellationToken, Task<HttpResponseMessage>> fetch)
    {
        token.ThrowIfCancellationRequested();
        if (!ValidateDirectory(sourceDirectory, ReleaseUpdateService.CurrentVersion) ||
            release.Version <= ReleaseUpdateService.CurrentVersion ||
            release.PackageBytes <= 0 || release.PackageBytes > MaxDownloadBytes)
            throw new InvalidOperationException("Version portable ou paquet invalide.");

        string versionsDirectory = Path.Combine(updateRoot, "Versions");
        EnsureNormalDirectory(updateRoot);
        EnsureNormalDirectory(versionsDirectory);
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(versionsDirectory, ".staging-" + id);
        string final = Path.Combine(versionsDirectory, "v" + release.Version + "-" + id);
        EnsureNormalDirectory(staging);
        string zip = Path.Combine(staging, "package.zip");
        string payload = Path.Combine(staging, "payload");
        try
        {
            string url = "https://github.com/LordKenny/ESALTclip/releases/download/v" + release.Version + "/ESALTClip-win-x64.zip";
            byte[] expected;
            using (var response = await fetch(new Uri(url + ".sha256"), token).ConfigureAwait(false))
            using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            using (var output = new MemoryStream())
            {
                var small = new byte[1024];
                int n;
                while ((n = await input.ReadAsync(small.AsMemory(), token).ConfigureAwait(false)) != 0)
                {
                    if (output.Length + n > 1024) throw new IOException("Somme SHA-256 trop longue.");
                    output.Write(small, 0, n);
                }
                var checksum = Encoding.ASCII.GetString(output.ToArray()).Trim();
                var match = Regex.Match(checksum, @"^([0-9a-fA-F]{64})[ \t]+\*?ESALTClip-win-x64\.zip$");
                if (!match.Success) throw new IOException("Somme SHA-256 invalide.");
                expected = Convert.FromHexString(match.Groups[1].Value);
            }
            using (var response = await fetch(new Uri(url), token).ConfigureAwait(false))
            using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            using (var output = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                if (response.Content.Headers.ContentLength is long length && length != release.PackageBytes)
                    throw new IOException("Taille du paquet différente de la release.");
                var buffer = new byte[128 * 1024];
                long total = 0;
                long lastProgress = 0;
                int n;
                while ((n = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
                {
                    total += n;
                    if (total > release.PackageBytes || total > MaxDownloadBytes) throw new IOException("Paquet trop volumineux.");
                    hash.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    if (total - lastProgress >= 1024 * 1024)
                    {
                        lastProgress = total;
                        progress.Report(85.0 * total / release.PackageBytes);
                    }
                }
                if (total != release.PackageBytes || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected))
                    throw new IOException("Paquet incomplet ou SHA-256 incorrect.");
            }

            progress.Report(86);
            EnsureNormalDirectory(payload);
            ExtractSafe(zip, payload, token);
            if (!ValidateDirectory(payload, release.Version))
                throw new IOException("Le paquet ne contient pas la version attendue d’ESALT Clip.");

            // Keep a bundled FFmpeg installation, including its notices, without changing the original.
            CopyKnownDirectory(Path.Combine(sourceDirectory, "ffmpeg"), Path.Combine(payload, "ffmpeg"), token);
            CopyKnownDirectory(Path.Combine(sourceDirectory, "ThirdParty", "FFmpeg"), Path.Combine(payload, "ThirdParty", "FFmpeg"), token);
            foreach (string tool in new[] { "ffmpeg.exe", "ffprobe.exe" })
            {
                string source = Path.Combine(sourceDirectory, tool);
                string target = Path.Combine(payload, tool);
                if (File.Exists(source) && !IsReparse(source) && !File.Exists(target))
                    File.Copy(source, target);
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(payload, final);
            progress.Report(100);
            return new PreparedUpdate(release.Version, Path.Combine(final, Exe));
        }
        finally
        {
            // Only remove this operation's newly created staging folder. Never remove an installed version.
            try { if (Directory.Exists(staging) && !IsReparse(staging)) Directory.Delete(staging, true); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }

    private static void ExtractSafe(string zip, string destination, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Count > 4096) throw new IOException("Trop de fichiers dans le paquet.");
        long total = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = entry.FullName.Replace('\\', '/');
            bool directory = name.EndsWith('/');
            string relative = name.TrimEnd('/');
            string[] parts = relative.Split('/');
            if (relative.Length == 0 || parts.Any(p => p.Length == 0 || p is "." or ".." ||
                p.EndsWith('.') || p.EndsWith(' ') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase)))
                throw new IOException("Chemin de fichier non autorisé dans le paquet.");
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new IOException("Lien interdit dans le paquet.");
            string target = Path.GetFullPath(Path.Combine(destination, Path.Combine(parts)));
            if (!target.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(target))
                throw new IOException("Chemin ambigu dans le paquet.");
            if (directory)
            {
                if (entry.Length != 0) throw new IOException("Entrée de dossier invalide.");
                Directory.CreateDirectory(target);
                continue;
            }
            if (entry.Length < 0 || entry.Length > MaxExtractBytes - total) throw new IOException("Paquet décompressé trop volumineux.");
            total += entry.Length;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[128 * 1024];
            long written = 0;
            int n;
            while ((n = source.Read(buffer, 0, buffer.Length)) != 0)
            {
                token.ThrowIfCancellationRequested();
                written += n;
                if (written > entry.Length) throw new IOException("Longueur décompressée invalide.");
                output.Write(buffer, 0, n);
            }
            if (written != entry.Length) throw new IOException("Entrée incomplète.");
        }
    }

    private static void CopyKnownDirectory(string source, string destination, CancellationToken token)
    {
        if (!Directory.Exists(source)) return;
        if (IsReparse(source)) throw new IOException("Dossier FFmpeg redirigé.");
        if (Directory.Exists(destination)) return; // a future release may already include FFmpeg
        Directory.CreateDirectory(destination);
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
        {
            token.ThrowIfCancellationRequested();
            if (IsReparse(file)) throw new IOException("Fichier FFmpeg redirigé.");
            long size = new FileInfo(file).Length;
            if (size > MaxExtractBytes - total) throw new IOException("Dossier FFmpeg trop volumineux.");
            total += size;
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        // The shared FFmpeg binary layout and its license files are flat.
        // Refuse rather than silently omit any subdirectories.
        if (Directory.EnumerateDirectories(source).Any()) throw new IOException("Structure FFmpeg non prise en charge.");
    }
}
