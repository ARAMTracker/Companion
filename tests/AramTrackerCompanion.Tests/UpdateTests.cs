using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Settings;
using AramTrackerCompanion.Updates;

namespace AramTrackerCompanion.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string BaseUrl = "https://example.test/api/v1/companion";
    private const string FileUrl = "https://github.com/ARAMTracker/Companion/releases/download/v1.3.0/ARAMTrackerCompanion.exe";

    private static readonly byte[] NewExe = Encoding.UTF8.GetBytes("the new companion");

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly TempDirectory _directory = new();

    private string PublicKey => _key.ExportSubjectPublicKeyInfoPem();

    public void Dispose()
    {
        _key.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void The_release_key_built_in_reads()
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(UpdateVerifier.PublicKey);

        Assert.Equal(256, key.KeySize);
    }

    [Fact]
    public void Only_a_signature_over_this_version_and_file_checks_out()
    {
        var release = Signed("1.3.0", NewExe);

        Assert.True(UpdateVerifier.IsSigned("1.3.0", release.Sha256, release.Signature, PublicKey));
        Assert.False(UpdateVerifier.IsSigned("1.3.1", release.Sha256, release.Signature, PublicKey));
        Assert.False(UpdateVerifier.IsSigned("1.3.0", Sha("other"u8.ToArray()), release.Signature, PublicKey));
        Assert.False(UpdateVerifier.IsSigned("1.3.0", release.Sha256, "not base64!", PublicKey));
        Assert.False(UpdateVerifier.IsSigned("1.3.0", release.Sha256, release.Signature));
    }

    [Theory]
    [InlineData("https://github.com/ARAMTracker/Companion/releases/download/v1/x.exe", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("https://aramtracker.com/companion.exe", true)]
    [InlineData("http://github.com/x.exe", false)]
    [InlineData("https://github.com.evil.example/x.exe", false)]
    [InlineData("https://example.com/x.exe", false)]
    public void Downloads_come_only_from_known_hosts_over_https(string url, bool allowed) =>
        Assert.Equal(allowed, UpdateVerifier.IsAllowedUrl(new Uri(url)));

    [Theory]
    [InlineData("1.3.0", false, "1.2.0", true)]
    [InlineData("1.2.0", false, "1.2.0", false)]
    [InlineData("1.1.0", false, "1.2.0", false)]
    [InlineData("1.1.0", true, "1.2.0", true)]
    [InlineData("1.2.0", true, "1.2.0", false)]
    [InlineData("1.3", false, "1.2.0", false)]
    public void Only_a_newer_version_installs_unless_the_website_rolled_back(string offered, bool rollback, string running, bool install) =>
        Assert.Equal(install, UpdateVerifier.ShouldInstall(new ReleaseInfo(offered, FileUrl, "", "", Rollback: rollback), running));

    [Fact]
    public async Task A_checked_release_is_downloaded_and_kept()
    {
        var release = Signed("1.3.0", NewExe);
        using var updates = Service(Heartbeat(release), currentVersion: "1.2.0");

        await updates.CheckAsync(CancellationToken.None);

        Assert.Equal("1.3.0", updates.Ready?.Version);
        Assert.Equal(NewExe, File.ReadAllBytes(updates.ReadyFile!));
    }

    [Fact]
    public async Task A_file_that_is_not_the_signed_one_is_deleted_and_nothing_is_ready()
    {
        var release = Signed("1.3.0", NewExe);
        using var updates = Service(Heartbeat(release, file: "something else"u8.ToArray()), currentVersion: "1.2.0");

        await updates.CheckAsync(CancellationToken.None);

        Assert.Null(updates.Ready);
        Assert.Equal("update_rejected", updates.LastErrorCode);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_directory.Path, "updates")));
    }

    [Fact]
    public async Task A_release_signed_with_another_key_is_never_downloaded()
    {
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var release = Signed("1.3.0", NewExe, stranger);
        var handler = Heartbeat(release);
        using var updates = Service(handler, currentVersion: "1.2.0");

        await updates.CheckAsync(CancellationToken.None);

        Assert.Null(updates.Ready);
        Assert.DoesNotContain(handler.Requests, r => r.Path.EndsWith(".exe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_version_that_failed_to_start_is_not_tried_again()
    {
        var release = Signed("1.3.0", NewExe);
        new SettingsService(_directory.Path).Update(s => s.FailedUpdateVersion = "1.3.0");
        using var updates = Service(Heartbeat(release), currentVersion: "1.2.0");

        await updates.CheckAsync(CancellationToken.None);

        Assert.Null(updates.Ready);
    }

    [Fact]
    public async Task The_check_in_carries_the_status_and_no_more()
    {
        var release = Signed("1.3.0", NewExe);
        var handler = Heartbeat(release);
        using var updates = Service(handler, currentVersion: "1.2.0");

        await updates.CheckAsync(CancellationToken.None);

        var checkIn = Assert.Single(handler.Requests, r => r.Path == "/api/v1/companion/heartbeat");
        Assert.Equal("Bearer atc_test", checkIn.Authorization);
        using var body = JsonDocument.Parse(checkIn.Body!);
        Assert.Equal(
            ["app_version", "client_connected", "outbox", "waiting"],
            body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, body.RootElement.GetProperty("outbox").GetInt32());
    }

    [Fact]
    public async Task After_a_day_without_the_website_GitHub_is_asked()
    {
        var release = Signed("1.3.0", NewExe);
        var manifest = JsonSerializer.Serialize(new { version = "1.3.0", sha256 = release.Sha256, signature = release.Signature });
        var handler = new StubHandler((request, _) => request.RequestUri!.Host switch
        {
            "example.test" => new HttpResponseMessage(HttpStatusCode.BadGateway),
            "api.github.com" => StubHandler.Json(HttpStatusCode.OK, $$"""
                {"assets":[{"name":"ARAMTrackerCompanion.exe","browser_download_url":"{{FileUrl}}"},
                           {"name":"release.json","browser_download_url":"https://github.com/ARAMTracker/Companion/releases/download/v1.3.0/release.json"}]}
                """),
            _ when request.RequestUri.AbsolutePath.EndsWith("release.json", StringComparison.Ordinal) => StubHandler.Json(HttpStatusCode.OK, manifest),
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(NewExe), RequestMessage = request },
        });

        new SettingsService(_directory.Path).Update(s => s.LastSiteContactAt = DateTimeOffset.UtcNow.AddHours(-2));
        using (var recent = Service(handler, currentVersion: "1.2.0"))
        {
            await recent.CheckAsync(CancellationToken.None);
            Assert.Null(recent.Ready);
        }

        new SettingsService(_directory.Path).Update(s => s.LastSiteContactAt = DateTimeOffset.UtcNow.AddDays(-2));
        using var silent = Service(handler, currentVersion: "1.2.0");
        await silent.CheckAsync(CancellationToken.None);

        Assert.Equal("1.3.0", silent.Ready?.Version);
    }

    [Fact]
    public void The_running_exe_steps_aside_and_comes_back_if_needed()
    {
        var exe = Path.Combine(_directory.Path, "ARAMTrackerCompanion.exe");
        var update = Path.Combine(_directory.Path, "update.exe");
        File.WriteAllText(exe, "old");
        File.WriteAllBytes(update, NewExe);

        UpdateInstaller.Swap(exe, update, Sha(NewExe));

        Assert.Equal(NewExe, File.ReadAllBytes(exe));
        Assert.Equal("old", File.ReadAllText(UpdateInstaller.OldPath(exe)));

        UpdateInstaller.Restore(exe);

        Assert.Equal("old", File.ReadAllText(exe));
        Assert.False(File.Exists(UpdateInstaller.OldPath(exe)));
    }

    [Fact]
    public void A_swap_whose_file_changed_on_the_way_is_undone()
    {
        var exe = Path.Combine(_directory.Path, "ARAMTrackerCompanion.exe");
        var update = Path.Combine(_directory.Path, "update.exe");
        File.WriteAllText(exe, "old");
        File.WriteAllBytes(update, NewExe);

        Assert.Throws<IOException>(() => UpdateInstaller.Swap(exe, update, Sha("different"u8.ToArray())));

        Assert.Equal("old", File.ReadAllText(exe));
    }

    [Fact]
    public void The_update_arguments_are_read()
    {
        string[] arguments = ["--minimized", "--updated-from=1.2.0", "--update-channel=abc"];

        Assert.Equal("1.2.0", UpdateInstaller.Argument(arguments, UpdateInstaller.UpdatedFromArgument));
        Assert.Equal("abc", UpdateInstaller.Argument(arguments, UpdateInstaller.ChannelArgument));
        Assert.Null(UpdateInstaller.Argument(["--minimized"], UpdateInstaller.ChannelArgument));
    }

    private UpdateService Service(StubHandler handler, string currentVersion)
    {
        var api = new AramTrackerApiService(BaseUrl, handler);
        var settings = new SettingsService(_directory.Path);
        var tokens = new TokenStore(_directory.Path);
        tokens.Save("atc_test");
        var authentication = new AuthenticationService(api, settings, tokens);

        return new UpdateService(api, authentication, settings, () => new HeartbeatRequest(currentVersion, true, 1, 0, null), _directory.Path, currentVersion, handler, PublicKey);
    }

    private static StubHandler Heartbeat(ReleaseInfo release, byte[]? file = null) => new((request, _) =>
        request.RequestUri!.AbsolutePath == "/api/v1/companion/heartbeat"
            ? StubHandler.Json(HttpStatusCode.OK, JsonSerializer.Serialize(new HeartbeatResponse(new InstallationInfo(1, "PC"), release), AramTrackerApiService.Json))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file ?? NewExe), RequestMessage = request });

    private ReleaseInfo Signed(string version, byte[] file, ECDsa? key = null)
    {
        var sha = Sha(file);
        var signature = (key ?? _key).SignData(Encoding.UTF8.GetBytes(UpdateVerifier.Message(version, sha)), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return new ReleaseInfo(version, FileUrl, sha, Convert.ToBase64String(signature));
    }

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
