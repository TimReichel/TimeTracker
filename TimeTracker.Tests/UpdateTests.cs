using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using TimeTracker.Services;
using TimeTracker.Services.Updates;

namespace TimeTracker.Tests;

public class ReleaseInfoTests
{
    private static string Json(string tag, bool prerelease = false, bool draft = false, params string[] assets) => $$"""
        {
          "tag_name": "{{tag}}", "prerelease": {{(prerelease ? "true" : "false")}}, "draft": {{(draft ? "true" : "false")}},
          "html_url": "https://github.com/TimReichel/TimeTracker/releases/tag/{{tag}}",
          "assets": [ {{string.Join(",", assets.Select(a => $$"""{ "name": "{{a}}", "browser_download_url": "https://example.invalid/{{a}}", "size": 42 }"""))}} ]
        }
        """;

    [Theory]
    [InlineData("v2.5.0", "2.5.0")]
    [InlineData("2.5", "2.5.0")]
    [InlineData("V10.0.1", "10.0.1")]
    [InlineData("v2.5.0+9e2890de", "2.5.0")]
    [InlineData("2.5.0-beta.1", "2.5.0")]
    public void TryParseVersion_AcceptsCommonTagFormats(string tag, string expected) =>
        Assert.Equal(Version.Parse(expected), ReleaseInfo.TryParseVersion(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("release-2025")]
    public void TryParseVersion_RejectsNonVersions(string? tag) => Assert.Null(ReleaseInfo.TryParseVersion(tag));

    [Fact]
    public void Parse_FindsPackageAndChecksum()
    {
        var release = ReleaseInfo.Parse(Json("v2.5.0", assets: ["TimeTracker-2.5.0-win-x64.zip", "TimeTracker-2.5.0-win-x64.zip.sha256", "other.txt"]))!;

        Assert.Equal(new Version(2, 5, 0), release.Version);
        Assert.Equal("TimeTracker-2.5.0-win-x64.zip", release.Package!.Name);
        Assert.Equal("TimeTracker-2.5.0-win-x64.zip.sha256", release.Checksum!.Name);
        Assert.Equal(42, release.Package.Size);
    }

    [Fact]
    public void Parse_WithoutMatchingAssets_HasNoPackage()
    {
        // e.g. 2.4.0 and older: no checksum yet, or a ZIP of a different version.
        var noChecksum = ReleaseInfo.Parse(Json("v2.4.0", assets: ["TimeTracker-2.4.0-win-x64.zip"]))!;
        var wrongVersion = ReleaseInfo.Parse(Json("v2.5.0", assets: ["TimeTracker-2.4.0-win-x64.zip"]))!;

        Assert.NotNull(noChecksum.Package);
        Assert.Null(noChecksum.Checksum);
        Assert.Null(wrongVersion.Package);
    }

    [Fact]
    public void Parse_IgnoresPrereleasesAndDrafts()
    {
        Assert.Null(ReleaseInfo.Parse(Json("v3.0.0", prerelease: true)));
        Assert.Null(ReleaseInfo.Parse(Json("v3.0.0", draft: true)));
    }

    [Theory]
    [InlineData("2.5.0", "2.4.0", true)]
    [InlineData("2.4.1", "2.4.0", true)]
    [InlineData("2.10.0", "2.9.0", true)] // numeric, not alphabetical
    [InlineData("2.4.0", "2.4.0.0", false)]
    [InlineData("2.4.0", "2.5.0", false)]
    public void IsNewerThan_ComparesNumerically(string latest, string current, bool expected)
    {
        var release = new ReleaseInfo(Version.Parse(latest), "v" + latest, "", []);
        Assert.Equal(expected, release.IsNewerThan(Version.Parse(current)));
    }
}

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"timetracker-update-test-{Guid.NewGuid():N}");

    public UpdateInstallerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* temp folder, cosmetic only */ }
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    [Fact]
    public void VerifySha256_AcceptsMatchingChecksumFile()
    {
        var file = Write("package.zip", "payload");

        Assert.True(UpdateInstaller.VerifySha256(file, $"{Sha256(file)}  package.zip"));
        Assert.True(UpdateInstaller.VerifySha256(file, Sha256(file).ToUpperInvariant() + "\r\n"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash  package.zip")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000  package.zip")]
    public void VerifySha256_RejectsWrongOrBrokenChecksums(string checksum) =>
        Assert.False(UpdateInstaller.VerifySha256(Write("package.zip", "payload"), checksum));

    [Fact]
    public void ExtractExe_TakesTimeTrackerExeFromTheZip()
    {
        var zip = Path.Combine(_dir, "package.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in new[] { ("TimeTracker.exe", "new exe"), ("README.md", "readme"), ("LICENSE", "mit") })
                using (var writer = new StreamWriter(archive.CreateEntry(name).Open()))
                    writer.Write(content);
        }
        var destination = Path.Combine(_dir, "TimeTracker.exe.new");

        UpdateInstaller.ExtractExe(zip, destination);

        Assert.Equal("new exe", File.ReadAllText(destination));
    }

    [Fact]
    public void ExtractExe_WithoutExe_Throws()
    {
        var zip = Path.Combine(_dir, "package.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            archive.CreateEntry("README.md");

        Assert.Throws<InvalidDataException>(() => UpdateInstaller.ExtractExe(zip, Path.Combine(_dir, "out.exe")));
    }

    [Fact]
    public void Swap_ReplacesExeAndKeepsOldOneAside()
    {
        var current = Write("TimeTracker.exe", "old");
        var newExe = Write("TimeTracker.exe.new", "new");
        Write("TimeTracker.exe.old", "leftover of an earlier update");

        UpdateInstaller.Swap(current, newExe);

        Assert.Equal("new", File.ReadAllText(current));
        Assert.Equal("old", File.ReadAllText(current + ".old"));
        Assert.False(File.Exists(newExe));
    }

    [Fact]
    public void Swap_WhenNewFileIsMissing_RestoresCurrentExe()
    {
        var current = Write("TimeTracker.exe", "old");

        Assert.ThrowsAny<IOException>(() => UpdateInstaller.Swap(current, Path.Combine(_dir, "missing.exe")));

        Assert.Equal("old", File.ReadAllText(current));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void CleanupLeftovers_RemovesOldAndNewFiles()
    {
        var current = Write("TimeTracker.exe", "exe");
        Write("TimeTracker.exe.old", "x");
        Write("TimeTracker.exe.new", "y");

        UpdateInstaller.CleanupLeftovers(current);

        Assert.Equal(["TimeTracker.exe"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void IsSelfUpdatable_OnlyForSingleFileBuilds()
    {
        var exe = Write("TimeTracker.exe", "exe");
        Assert.True(UpdateInstaller.IsSelfUpdatable(exe));

        Write("TimeTracker.dll", "framework-dependent build output");
        Assert.False(UpdateInstaller.IsSelfUpdatable(exe));

        Assert.False(UpdateInstaller.IsSelfUpdatable(Write("dotnet.exe", "host")));
        Assert.False(UpdateInstaller.IsSelfUpdatable(null));
    }

    [Fact]
    public void CanWrite_DetectsWritableFolder()
    {
        Assert.True(UpdateInstaller.CanWrite(_dir));
        Assert.False(UpdateInstaller.CanWrite(Path.Combine(_dir, "does-not-exist")));
        Assert.Empty(Directory.GetFiles(_dir)); // the probe file is removed again
    }
}

/// <summary>The whole flow against a fake GitHub (no network) and a dummy .exe in a temp folder.</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"timetracker-updater-{Guid.NewGuid():N}");
    private readonly string _exe;
    private readonly SettingsService _settings;
    private readonly Dictionary<string, byte[]> _responses = new();

    public UpdateServiceTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "app"));
        _exe = Path.Combine(_dir, "app", "TimeTracker.exe");
        File.WriteAllText(_exe, "running 2.4.0");
        _settings = new SettingsService(Path.Combine(_dir, "settings.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* temp folder, cosmetic only */ }
    }

    private UpdateService CreateService(string? exePath = null, Func<string, Version?>? readVersion = null) =>
        new(_settings, new HttpClient(new FakeGitHub(_responses)), exePath ?? _exe, Path.Combine(_dir, "work"),
            readVersion ?? (path => File.ReadAllText(path) == "new 2.5.0" ? new Version(2, 5, 0) : new Version(0, 0, 1)))
        {
            InstalledVersion = new Version(2, 4, 0),
        };

    private void PublishRelease(string version, string exeContent = "new 2.5.0", bool withChecksum = true, bool corruptChecksum = false)
    {
        var zipName = $"TimeTracker-{version}-win-x64.zip";
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(archive.CreateEntry("TimeTracker.exe").Open()))
            writer.Write(exeContent);
        var bytes = zip.ToArray();
        var hash = corruptChecksum ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        _responses[$"https://example.invalid/{zipName}"] = bytes;
        var assets = $$"""{ "name": "{{zipName}}", "browser_download_url": "https://example.invalid/{{zipName}}", "size": {{bytes.Length}} }""";
        if (withChecksum)
        {
            _responses[$"https://example.invalid/{zipName}.sha256"] = Encoding.ASCII.GetBytes($"{hash}  {zipName}");
            assets += $$""", { "name": "{{zipName}}.sha256", "browser_download_url": "https://example.invalid/{{zipName}}.sha256", "size": 90 }""";
        }
        _responses["https://api.github.com/repos/TimReichel/TimeTracker/releases/latest"] = Encoding.UTF8.GetBytes(
            $$"""{ "tag_name": "v{{version}}", "prerelease": false, "draft": false, "html_url": "", "assets": [ {{assets}} ] }""");
    }

    [Fact]
    public async Task NewRelease_IsDownloadedVerifiedAndStaged()
    {
        PublishRelease("2.5.0");
        using var service = CreateService();
        service.IsBusy = () => true; // no restart during the test
        var notifications = new List<string>();
        service.Notification += (title, _) => notifications.Add(title);

        var status = await service.CheckAsync(manual: false);

        Assert.StartsWith("Version 2.5.0 is ready", status);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe)); // the running exe stays untouched
        Assert.Equal("new 2.5.0", File.ReadAllText(_exe + ".new"));
        Assert.Equal(new Version(2, 5, 0), service.PendingVersion);
        Assert.Equal(["Update ready"], notifications);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "work"))); // downloaded ZIP removed
    }

    [Fact]
    public async Task ApplyStagedUpdate_SwapsTheExe()
    {
        PublishRelease("2.5.0");
        using var service = CreateService();
        service.IsBusy = () => true;
        await service.CheckAsync(manual: false);

        Assert.True(service.ApplyStagedUpdate(out var error), error);

        Assert.Equal("new 2.5.0", File.ReadAllText(_exe));
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe + ".old"));
        // e.g. starting the new process failed: no second download, it starts next time
        service.AbandonUpdate();
        Assert.Contains("starts with the next start", await service.CheckAsync(manual: true));
    }

    [Fact]
    public void ApplyStagedUpdate_WithoutStagedUpdate_Fails()
    {
        using var service = CreateService();

        Assert.False(service.ApplyStagedUpdate(out var error));
        Assert.NotNull(error);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
    }

    [Fact]
    public async Task SameVersion_ChangesNothing()
    {
        PublishRelease("2.4.0");
        using var service = CreateService();

        var status = await service.CheckAsync(manual: true);

        Assert.Contains("up to date", status);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
    }

    [Fact]
    public async Task WrongChecksum_KeepsCurrentExe()
    {
        PublishRelease("2.5.0", corruptChecksum: true);
        using var service = CreateService();

        var status = await service.CheckAsync(manual: false);

        Assert.StartsWith("Update check failed", status);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
        Assert.False(File.Exists(_exe + ".new"));
        Assert.Null(service.PendingVersion);
    }

    [Fact]
    public async Task PackageWithUnexpectedVersion_IsRejected()
    {
        PublishRelease("2.5.0", exeContent: "something else");
        using var service = CreateService();

        var status = await service.CheckAsync(manual: false);

        Assert.Contains("instead of 2.5.0", status);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
        Assert.False(File.Exists(_exe + ".new"));
    }

    [Fact]
    public async Task ReleaseWithoutChecksum_IsOnlyAnnounced()
    {
        PublishRelease("2.5.0", withChecksum: false);
        using var service = CreateService();
        var notifications = new List<string>();
        service.Notification += (title, _) => notifications.Add(title);

        await service.CheckAsync(manual: false);
        await service.CheckAsync(manual: false); // announced only once per version

        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
        Assert.Equal(["Update available"], notifications);
    }

    [Fact]
    public async Task BuildOutput_IsNotReplaced()
    {
        PublishRelease("2.5.0");
        File.WriteAllText(Path.Combine(_dir, "app", "TimeTracker.dll"), "dev build");
        using var service = CreateService();

        var status = await service.CheckAsync(manual: true);

        Assert.Contains("cannot update itself", status);
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
    }

    [Fact]
    public async Task AutomaticCheck_RespectsSetting()
    {
        PublishRelease("2.5.0");
        _settings.Update(s => s.AutoUpdateEnabled = false);
        using var service = CreateService();

        Assert.Contains("switched off", await service.CheckAsync(manual: false));
        Assert.Equal("running 2.4.0", File.ReadAllText(_exe));
    }

    [Fact]
    public async Task Offline_ReportsFailureWithoutThrowing()
    {
        using var service = CreateService(); // no responses -> 404

        Assert.StartsWith("Update check failed", await service.CheckAsync(manual: true));
    }

    [Fact]
    public async Task Restart_IsRequestedOnceTheUserIsNotBusy()
    {
        PublishRelease("2.5.0");
        using var service = CreateService();
        var busy = true;
        service.IsBusy = () => busy;
        var restarted = new TaskCompletionSource();
        service.RestartRequested += () => restarted.TrySetResult();

        await service.CheckAsync(manual: false);
        busy = false;

        // First attempt 10 s after installing.
        Assert.Same(restarted.Task, await Task.WhenAny(restarted.Task, Task.Delay(TimeSpan.FromSeconds(20))));
    }

    private sealed class FakeGitHub(Dictionary<string, byte[]> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responses.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
