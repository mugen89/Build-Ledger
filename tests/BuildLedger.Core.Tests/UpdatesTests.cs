using System.Net;
using System.Text;
using BuildLedger.Core;

namespace BuildLedger.Core.Tests;

public sealed class UpdatesTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("bl-updates-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    const string Owner = "owner", Repo = "repo";
    const string LatestUrl = "https://api.github.com/repos/owner/repo/releases/latest";
    const string ExeUrl = "https://example.test/dl/BuildLedger.exe";
    const string SumsUrl = "https://example.test/dl/SHA256SUMS.txt";

    static string ReleaseJson(string tag, long size, bool withSums = true, bool prerelease = false, bool withExe = true)
    {
        var exe = withExe ? "{ \"name\": \"BuildLedger.exe\", \"size\": " + size + ", \"browser_download_url\": \"" + ExeUrl + "\" }," : "";
        var sums = withSums ? "{ \"name\": \"SHA256SUMS.txt\", \"size\": 100, \"browser_download_url\": \"" + SumsUrl + "\" }," : "";
        return $$"""
            {
              "tag_name": "{{tag}}",
              "name": "Build Ledger {{tag.TrimStart('v')}}",
              "body": "## What's new\r\n- Faster boards\r\n\r\n<!-- end of changes -->\r\n\r\n**Install:** download it",
              "html_url": "https://github.com/owner/repo/releases/tag/{{tag}}",
              "draft": false,
              "prerelease": {{(prerelease ? "true" : "false")}},
              "assets": [
                {{exe}}
                {{sums}}
                { "name": "BuildLedger-fd.exe", "size": 5, "browser_download_url": "https://example.test/dl/BuildLedger-fd.exe" }
              ]
            }
            """;
    }

    static byte[] FakeExe(int length = 4096)
    {
        var bytes = new byte[length];
        new Random(7).NextBytes(bytes);
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        return bytes;
    }

    static string Sha256(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(respond(request));
        }
    }

    static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8) };
    static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    // ---------------------------------------------------------------- versions

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("V0.10.0", "0.10.0")]
    [InlineData("v2.0.1-beta.3", "2.0.1")]
    [InlineData("v3", "3.0.0")]
    public void Parses_release_tags(string tag, string expected)
    {
        Assert.True(Updates.TryParseVersion(tag, out var v));
        Assert.Equal(Version.Parse(expected), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData(null)]
    public void Rejects_tags_that_are_not_versions(string? tag) => Assert.False(Updates.TryParseVersion(tag, out _));

    [Fact]
    public void Compares_versions_numerically()
    {
        Assert.True(Updates.IsNewer(new Version(0, 10, 0), new Version(0, 9, 9)));
        Assert.True(Updates.IsNewer(new Version(1, 0, 1), new Version(1, 0, 0, 0)));
        Assert.False(Updates.IsNewer(new Version(1, 2), new Version(1, 2, 0)));
        Assert.False(Updates.IsNewer(new Version(1, 2, 0), new Version(1, 3, 0)));
    }

    // ---------------------------------------------------------------- releases

    [Fact]
    public void Picks_the_matching_download_from_a_newer_release()
    {
        var release = Updates.ParseRelease(ReleaseJson("v0.2.0", 4096));
        var info = Updates.ToUpdate(release, new Version(0, 1, 0), "BuildLedger.exe");

        Assert.NotNull(info);
        Assert.Equal("0.2.0", info.VersionText);
        Assert.Equal("Build Ledger 0.2.0", info.Title);
        Assert.Equal("## What's new\n- Faster boards", info.Notes);
        Assert.Equal(ExeUrl, info.DownloadUrl);
        Assert.Equal(4096, info.Size);
        Assert.Equal(SumsUrl, info.ChecksumsUrl);
        Assert.True(info.CanDownload);

        var fd = Updates.ToUpdate(release, new Version(0, 1, 0), "BuildLedger-fd.exe");
        Assert.Equal("https://example.test/dl/BuildLedger-fd.exe", fd!.DownloadUrl);
    }

    [Fact]
    public void Ignores_releases_that_are_not_newer_or_are_prereleases()
    {
        Assert.Null(Updates.ToUpdate(Updates.ParseRelease(ReleaseJson("v0.1.0", 1)), new Version(0, 1, 0), "BuildLedger.exe"));
        Assert.Null(Updates.ToUpdate(Updates.ParseRelease(ReleaseJson("v0.0.9", 1)), new Version(0, 1, 0), "BuildLedger.exe"));
        Assert.Null(Updates.ToUpdate(Updates.ParseRelease(ReleaseJson("v9.0.0", 1, prerelease: true)), new Version(0, 1, 0), "BuildLedger.exe"));
    }

    [Fact]
    public void A_release_without_this_builds_download_is_reported_but_not_installable()
    {
        var info = Updates.ToUpdate(Updates.ParseRelease(ReleaseJson("v0.2.0", 1, withExe: false)), new Version(0, 1, 0), "BuildLedger.exe");
        Assert.NotNull(info);
        Assert.False(info.CanDownload);
    }

    [Fact]
    public void Reads_sha256sum_files()
    {
        var hash = new string('a', 64);
        var map = Updates.ParseChecksums($"﻿{hash}  BuildLedger.exe\r\n{hash.ToUpperInvariant()} *BuildLedger-fd.exe\nnot a line\n");
        Assert.Equal(hash, map["BuildLedger.exe"]);
        Assert.Equal(hash, map["buildledger-FD.exe"]);
        Assert.Equal(2, map.Count);
    }

    // ---------------------------------------------------------------- client

    [Fact]
    public async Task No_releases_yet_means_up_to_date()
    {
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var info = await new UpdateClient(http, Owner, Repo).FindUpdateAsync(new Version(0, 1, 0), "BuildLedger.exe");
        Assert.Null(info);
    }

    [Fact]
    public async Task Finds_an_update_through_the_api_and_a_custom_feed()
    {
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/releases/latest") ? Ok(ReleaseJson("v0.3.0", 10)) : new HttpResponseMessage(HttpStatusCode.NotFound));
        var http = new HttpClient(handler);

        var info = await new UpdateClient(http, Owner, Repo).FindUpdateAsync(new Version(0, 1, 0), "BuildLedger.exe");
        Assert.Equal("0.3.0", info!.VersionText);
        Assert.Equal(LatestUrl, handler.Requests[0]);

        await new UpdateClient(http, Owner, Repo, "http://localhost:8765/").FindUpdateAsync(new Version(0, 1, 0), "BuildLedger.exe");
        Assert.Equal("http://localhost:8765/repos/owner/repo/releases/latest", handler.Requests[1]);
    }

    [Fact]
    public async Task Rate_limits_are_reported_plainly()
    {
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new UpdateClient(http, Owner, Repo).FindUpdateAsync(new Version(0, 1, 0), "BuildLedger.exe"));
        Assert.Contains("limiting", ex.Message);
    }

    UpdateInfo Info(byte[] exe, bool withSums = true) =>
        Updates.ToUpdate(Updates.ParseRelease(ReleaseJson("v0.2.0", exe.Length, withSums)), new Version(0, 1, 0), "BuildLedger.exe")!;

    [Fact]
    public async Task Downloads_and_verifies_the_checksum()
    {
        var exe = FakeExe();
        var http = new HttpClient(new FakeHandler(r => r.RequestUri!.ToString() == SumsUrl
            ? Ok($"{Sha256(exe)}  BuildLedger.exe\n{new string('0', 64)}  BuildLedger-fd.exe\n")
            : Ok(exe)));
        var dest = Path.Combine(_dir, "BuildLedger.exe.new");
        var progress = new List<double>();

        await new UpdateClient(http, Owner, Repo).DownloadAsync(Info(exe), dest, new SyncProgress(progress.Add));

        Assert.Equal(exe, File.ReadAllBytes(dest));
        Assert.Equal(1, progress[^1]);
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task A_checksum_mismatch_leaves_nothing_behind()
    {
        var exe = FakeExe();
        var http = new HttpClient(new FakeHandler(r => r.RequestUri!.ToString() == SumsUrl ? Ok($"{new string('b', 64)}  BuildLedger.exe") : Ok(exe)));
        var dest = Path.Combine(_dir, "BuildLedger.exe.new");

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => new UpdateClient(http, Owner, Repo).DownloadAsync(Info(exe), dest));
        Assert.Contains("checksum", ex.Message);
        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task A_checksum_list_without_the_file_is_refused()
    {
        var exe = FakeExe();
        var http = new HttpClient(new FakeHandler(r => r.RequestUri!.ToString() == SumsUrl ? Ok($"{Sha256(exe)}  Other.exe") : Ok(exe)));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateClient(http, Owner, Repo).DownloadAsync(Info(exe), Path.Combine(_dir, "x.new")));
    }

    [Fact]
    public async Task Truncated_or_non_program_downloads_are_refused()
    {
        var exe = FakeExe();
        var truncated = new HttpClient(new FakeHandler(_ => Ok(exe[..100])));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateClient(truncated, Owner, Repo).DownloadAsync(Info(exe, withSums: false), Path.Combine(_dir, "a.new")));

        var html = Encoding.UTF8.GetBytes(new string('x', exe.Length));
        var notExe = new HttpClient(new FakeHandler(_ => Ok(html)));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateClient(notExe, Owner, Repo).DownloadAsync(Info(exe, withSums: false), Path.Combine(_dir, "b.new")));

        Assert.Empty(Directory.GetFiles(_dir));
    }

    /// <summary>Progress&lt;T&gt; posts to the thread pool; this one reports inline so the test sees every value.</summary>
    sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    // ---------------------------------------------------------------- swapping the exe

    [Fact]
    public void Swaps_the_exe_and_cleans_up_afterwards()
    {
        var exe = Path.Combine(_dir, "BuildLedger.exe");
        File.WriteAllText(exe, "old");
        var staged = SelfUpdate.StagingPath(exe);
        File.WriteAllText(staged, "new");

        var old = SelfUpdate.Swap(exe, staged);

        Assert.Equal("new", File.ReadAllText(exe));
        Assert.Equal("old", File.ReadAllText(old));
        Assert.False(File.Exists(staged));

        File.WriteAllText(exe + ".new.part", "partial");
        File.WriteAllText(Path.Combine(_dir, "BuildLedger.exe.config"), "keep me");
        Assert.Equal(2, SelfUpdate.Cleanup(exe));
        Assert.True(File.Exists(exe));
        Assert.True(File.Exists(Path.Combine(_dir, "BuildLedger.exe.config")));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void A_failed_swap_puts_the_old_exe_back()
    {
        var exe = Path.Combine(_dir, "BuildLedger.exe");
        File.WriteAllText(exe, "old");
        Assert.Throws<FileNotFoundException>(() => SelfUpdate.Swap(exe, exe + ".missing"));
        Assert.Equal("old", File.ReadAllText(exe));
        Assert.True(SelfUpdate.CanWriteNextTo(exe));
    }
}
