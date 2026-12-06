using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using ClipForge.Helpers;

if (args.Length != 2) throw new ArgumentException("Expected 0.3.8 publish folder and 0.3.9 ZIP");
string source = Path.GetFullPath(args[0]);
string zip = Path.GetFullPath(args[1]);
string root = Path.Combine(Path.GetTempPath(), "esalt-updater-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var progress = new Progress<double>(_ => { });
var target = new Version(0, 3, 9);
var page = new Uri("https://github.com/LordKenny/ESALTclip/releases/tag/v0.3.9");

static void Require(bool ok, string description)
{
    if (!ok) throw new Exception("FAIL: " + description);
    Console.WriteLine("PASS: " + description);
}
static string Hash(string file)
{
    using var stream = File.OpenRead(file);
    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
}
static Func<Uri, CancellationToken, Task<HttpResponseMessage>> Transport(string archive, string checksum, CancellationTokenSource? cancel = null) =>
    (uri, token) =>
    {
        token.ThrowIfCancellationRequested();
        if (uri.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(checksum + "  ESALTClip-win-x64.zip")
            });
        if (cancel is not null) { cancel.Cancel(); token.ThrowIfCancellationRequested(); }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(File.OpenRead(archive))
        });
    };
static async Task Reject(Func<Task> action, string message)
{
    try { await action(); }
    catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
    {
        Console.WriteLine("PASS: " + message + " (" + ex.GetType().Name + ")");
        return;
    }
    throw new Exception("FAIL: " + message);
}
try
{
    string local = Path.Combine(root, "local");
    string installed = Path.Combine(local, "Programs", "ESALT Clip");
    string installedUpdates = Path.Combine(installed, "Updates");
    string portableStore = Path.Combine(local, "ESALTClip");
    Directory.CreateDirectory(installed);
    Require(PortableUpdateInstaller.ResolveUpdateRoot(installed,local)==portableStore,"missing install marker stays portable");
    File.WriteAllText(Path.Combine(installed,"ESALTClip.installed"),"ESALT installed v1");
    Require(PortableUpdateInstaller.ResolveUpdateRoot(installed,local)==installedUpdates,"setup uses isolated update store");
    string managed=Path.Combine(installedUpdates,"Versions","v0.6.4-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(managed);
    Require(PortableUpdateInstaller.ResolveUpdateRoot(managed,local)==installedUpdates,"updated installed executable retains store");
    Require(PortableUpdateInstaller.ResolveUpdateRoot(source,local)==portableStore,"external portable stays isolated");
    Require(PortableUpdateInstaller.ResolveUpdateRoot(Path.Combine(installedUpdates,"Versions","unknown"),local)==portableStore,"unknown folder stays portable");
    var release = new AvailableRelease(target, page, "fixture only", new FileInfo(zip).Length);
    string originalHash = Hash(Path.Combine(source, "ESALTClip.dll"));
    string keep = Path.Combine(source, "keep-test.txt");
    File.WriteAllText(keep, "original");
    string ffmpeg = Path.Combine(source, "ffmpeg");
    Directory.CreateDirectory(ffmpeg);
    File.WriteAllText(Path.Combine(ffmpeg, "fixture.txt"), "preserve");
    var prepared = await PortableUpdateInstaller.PrepareCoreAsync(release, progress,
        CancellationToken.None, source, root, Transport(zip, Hash(zip)));
    string folder = Path.GetDirectoryName(prepared.Executable)!;
    Require(File.Exists(prepared.Executable), "0.3.8 to 0.3.9: actual published package prepared");
    Require(File.ReadAllText(Path.Combine(folder, "ESALTClip.portable")).Trim() == "0.3.9", "correct target marker");
    Require(Hash(Path.Combine(source, "ESALTClip.dll")) == originalHash && File.ReadAllText(keep) == "original", "original installation intact");
    Require(File.ReadAllText(Path.Combine(folder, "ffmpeg", "fixture.txt")) == "preserve", "bundled FFmpeg directory preserved");
    Require(!File.Exists(Path.Combine(root, "active-version.txt")), "download does not activate or restart app");
    string versions = Path.Combine(root, "Versions");
    int count = Directory.GetDirectories(versions).Length;
    await Reject(() => PortableUpdateInstaller.PrepareCoreAsync(release, progress,
        CancellationToken.None, source, root, Transport(zip, new string('0',64))), "wrong SHA-256 rejected");
    await Reject(() => PortableUpdateInstaller.PrepareCoreAsync(release with { PackageBytes = release.PackageBytes + 1 },
        progress, CancellationToken.None, source, root, Transport(zip, Hash(zip))), "wrong length rejected");
    using (var cancellation = new CancellationTokenSource())
        await Reject(() => PortableUpdateInstaller.PrepareCoreAsync(release, progress,
            cancellation.Token, source, root, Transport(zip, Hash(zip), cancellation)), "cancellation during transport");
    await Reject(() => PortableUpdateInstaller.PrepareCoreAsync(release with { Version = new Version(0,3,8) },
        progress, CancellationToken.None, source, root, Transport(zip, Hash(zip))), "same version rejected");
    string bad = Path.Combine(root, "bad.zip");
    using (var archive = ZipFile.Open(bad, ZipArchiveMode.Create))
    using (var writer = new StreamWriter(archive.CreateEntry("../escape-test.txt").Open()))
        writer.Write("blocked");
    await Reject(() => PortableUpdateInstaller.PrepareCoreAsync(release with { PackageBytes = new FileInfo(bad).Length },
        progress, CancellationToken.None, source, root, Transport(bad, Hash(bad))), "ZIP traversal rejected");
    Require(Directory.GetDirectories(versions).Length == count &&
        !Directory.EnumerateDirectories(versions, ".staging-*").Any(), "failed and cancelled updates leave no staging folders");
    Require(File.Exists(prepared.Executable) && Hash(Path.Combine(source, "ESALTClip.dll")) == originalHash, "successful and original versions survive failures");

    // Construct two older managed fixtures using real published files.
    string old = Path.Combine(versions, "v0.3.8-" + Guid.NewGuid().ToString("N"));
    string protectedOld = Path.Combine(versions, "v0.3.8-" + Guid.NewGuid().ToString("N"));
    foreach (var dir in new[] { old, protectedOld })
    {
        Directory.CreateDirectory(dir);
        foreach (string file in new[] { "ESALTClip.dll", "ESALTClip.exe", "ESALTClip.portable" })
            File.Copy(Path.Combine(source, file), Path.Combine(dir, file));
    }
    File.WriteAllText(Path.Combine(protectedOld, "personal-data.txt"), "keep");
    Require(PortableUpdateInstaller.PruneOldVersions(root, folder, target) == 0 &&
        Directory.Exists(old), "no pruning before activation");
    File.WriteAllText(Path.Combine(root, "active-version.txt"), Path.GetFileName(folder));
    Require(PortableUpdateInstaller.PruneOldVersions(root, folder, target) == 1 &&
        !Directory.Exists(old), "older managed version pruned after activation");
    Require(File.Exists(Path.Combine(protectedOld, "personal-data.txt")) &&
        File.Exists(prepared.Executable) && File.Exists(keep), "active version, original folder and unknown files protected");
}
finally
{
    Directory.Delete(root, true);
}
Console.WriteLine("ALL PORTABLE UPDATE TESTS PASSED");
