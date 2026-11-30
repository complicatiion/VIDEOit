using System.Net;
using System.Text;
using VIDEOit.Core.Diagnostics;
using VIDEOit.Core.Settings;
using VIDEOit.Core.Updates;
using Xunit;

namespace VIDEOit.Core.Tests;

[CollectionDefinition("log", DisableParallelization = true)]
public sealed class LogCollection;

/// <summary>0.0.8: log off by default with levels, crash report switch, opt-in update check.</summary>
[Collection("log")]
public sealed class Release008Tests
{
    [Fact]
    public void DiagnosticsDefaults()
    {
        var s = new AppSettings();
        Assert.False(s.LogEnabled);
        Assert.False(s.LogVerbose);
        Assert.True(s.CrashReports);
        Assert.False(s.UpdateCheck);
        Assert.Equal("", s.UpdateConsent);
    }

    [Fact]
    public void LogWritesOnlyWhenSwitchedOnAndByLevel()
    {
        var folder = TestFiles.TempFolder();
        var (enabled, verbose) = (Log.Enabled, Log.Verbose);
        try
        {
            Log.Initialize(folder, "test");
            Log.Enabled = false;
            Log.Warn("off warn");
            Log.Error("off error");
            Assert.False(File.Exists(Log.CurrentFile));

            Log.Enabled = true;
            Log.Verbose = false;
            Log.Info("normal info");
            Log.Debug("normal debug");
            Log.Warn("normal warn");
            var text = File.ReadAllText(Log.CurrentFile!);
            Assert.Contains("normal warn", text);
            Assert.DoesNotContain("normal info", text);
            Assert.DoesNotContain("normal debug", text);

            Log.Verbose = true;
            Log.Info("verbose info");
            Log.Debug("verbose debug", new InvalidOperationException("boom"));
            text = File.ReadAllText(Log.CurrentFile!);
            Assert.Contains("verbose info", text);
            Assert.Contains("verbose debug: InvalidOperationException: boom", text);
        }
        finally
        {
            (Log.Enabled, Log.Verbose) = (enabled, verbose);
        }
    }

    [Fact]
    public void DeleteAllKeepsRunningSessionFiles()
    {
        var folder = TestFiles.TempFolder();
        File.WriteAllText(Path.Combine(folder, "VIDEOit-2026-11-01.log"), "x");
        File.WriteAllText(Path.Combine(folder, "crash-20261101-120000-1.log"), "x");
        File.WriteAllText(Path.Combine(folder, "running-1234.marker"), "x");
        File.WriteAllText(Path.Combine(folder, "mpv-1234.log"), "x");
        Assert.Equal(2, Log.DeleteAll(folder));
        Assert.Equal(["mpv-1234.log", "running-1234.marker"], Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void CleanupByAgeAndTotalSize()
    {
        var folder = TestFiles.TempFolder();
        var old = Path.Combine(folder, "VIDEOit-2026-01-01.log");
        File.WriteAllText(old, "old");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-(Log.KeepDays + 1)));
        // Three files of 4 MB: the oldest goes (10 MB in all).
        for (var i = 0; i < 3; i++)
        {
            var f = Path.Combine(folder, $"VIDEOit-2026-11-1{i}.log");
            File.WriteAllBytes(f, new byte[4 * 1024 * 1024]);
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-10 + i));
        }

        Log.Cleanup(folder);
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(Path.Combine(folder, "VIDEOit-2026-11-10.log")));
        Assert.True(File.Exists(Path.Combine(folder, "VIDEOit-2026-11-11.log")));
        Assert.True(File.Exists(Path.Combine(folder, "VIDEOit-2026-11-12.log")));
    }

    [Fact]
    public void CrashReportsSwitchedOffWriteNothing()
    {
        var folder = TestFiles.TempFolder();
        var before = CrashReport.Enabled;
        try
        {
            CrashReport.Enabled = false;
            var crash = new CrashReport(folder, 4242);
            crash.Begin("test");
            crash.Add("line");
            crash.Flush();
            Assert.Null(crash.Write("test", new InvalidOperationException("x")));
            Assert.Empty(Directory.GetFiles(folder));

            CrashReport.Enabled = true;
            crash.Begin("test");
            Assert.True(File.Exists(crash.MarkerFile));
            Assert.NotNull(crash.Write("test", new InvalidOperationException("x")));
            crash.End();
        }
        finally
        {
            CrashReport.Enabled = before;
        }
    }

    [Theory]
    [InlineData("0.0.8", "0.0.8")]
    [InlineData("v0.0.9", "0.0.9")]
    [InlineData("V1.2", "1.2.0")]
    [InlineData("0.1.0-beta", "0.1.0")]
    [InlineData("0.0.8+abc123", "0.0.8")]
    public void VersionTags(string tag, string expected) => Assert.Equal(Version.Parse(expected), UpdateCheck.Parse(tag) is { } v ? new Version(v.Major, v.Minor, v.Build) : null);

    [Fact]
    public void VersionTagGarbage() => Assert.Null(UpdateCheck.Parse("latest"));

    [Theory]
    [InlineData("v0.0.9", "0.0.8", UpdateState.Available)]
    [InlineData("0.0.8", "0.0.8", UpdateState.UpToDate)]
    [InlineData("0.0.7", "0.0.8", UpdateState.UpToDate)]
    [InlineData("0.1.0", "0.0.8", UpdateState.Available)]
    public async Task LatestReleaseIsCompared(string tag, string current, UpdateState expected)
    {
        var handler = new FakeHandler(HttpStatusCode.OK, $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/complicatiion/VIDEOit/releases/tag/{{tag}}"}""");
        var r = await UpdateCheck.CheckAsync(current, handler);
        Assert.Equal(expected, r.State);
        Assert.Contains(tag, r.Url);
        Assert.Equal("api.github.com", handler.Request!.RequestUri!.Host);
        Assert.EndsWith("/repos/complicatiion/VIDEOit/releases/latest", handler.Request.RequestUri.AbsolutePath);
        Assert.Contains("VIDEOit", handler.Request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task FailuresAreReportedNotThrown()
    {
        Assert.Equal(UpdateState.Failed, (await UpdateCheck.CheckAsync("0.0.8", new FakeHandler(HttpStatusCode.NotFound, "{}"))).State);
        Assert.Equal(UpdateState.Failed, (await UpdateCheck.CheckAsync("0.0.8", new FakeHandler(HttpStatusCode.OK, "not json"))).State);
        Assert.Equal(UpdateState.Failed, (await UpdateCheck.CheckAsync("0.0.8", new FakeHandler(HttpStatusCode.OK, """{"tag_name":"nightly"}"""))).State);
        Assert.Equal(UpdateState.Failed, (await UpdateCheck.CheckAsync("0.0.8", new ThrowingHandler())).State);
    }

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("no network");
    }
}
