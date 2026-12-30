using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbidLab.Server;
using RabbidLab.Updater;

namespace RabbidLab.Tests;

/// <summary>the update engine alone, with a fake release source and a fake host</summary>
public sealed class UpdateEngineTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "rabbidlab-engine-" + Guid.NewGuid().ToString("N"));
    private readonly RSA release = RSA.Create(2048);
    private readonly FakeRunner runner = new();
    private readonly Source source = new();
    private readonly Host host;

    public UpdateEngineTests()
    {
        Directory.CreateDirectory(folder);
        host = new Host(folder);
    }

    public void Dispose()
    {
        release.Dispose();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private UpdateEngine Engine(Action<UpdateOptions>? change = null, IInstallerRunner? other = null)
    {
        var options = new UpdateOptions
        {
            SettleTime = TimeSpan.Zero,
            InstallWait = TimeSpan.Zero,
            Announce = TimeSpan.Zero,
            RetryPieceAfter = TimeSpan.FromMilliseconds(10),
            ReleasePublicKey = release.ExportSubjectPublicKeyInfoPem(),
        };
        change?.Invoke(options);
        return new UpdateEngine(options, source, host, other ?? runner, NullLogger<UpdateEngine>.Instance);
    }

    private void Offer(string version, byte[] installer, string product = "Rabbid Lab")
    {
        var sha = Convert.ToHexStringLower(SHA256.HashData(installer));
        var signature = Convert.ToBase64String(release.SignData(Release.Message(version, sha, installer.Length, product), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        source.Offer = new UpdateOffer(version, installer.Length, sha, "https://source.test/" + version, signature);
        source.Installer = installer;
    }

    [Fact]
    public async Task A_release_signed_for_the_other_edition_is_never_installed()
    {
        // the same key signed it, for the other product
        Offer("3.2.0", "pretend installer"u8.ToArray(), "Rabbid Lab Dev");

        var asRelease = await Engine().TryNow(CancellationToken.None);
        host.ProductName = "Rabbid Lab Dev";
        var asDev = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Current, asRelease.Status);
        Assert.Contains("is not signed with the Rabbid Lab release key", asRelease.Message);
        Assert.Equal(UpdateStatus.Installing, asDev.Status);
        Assert.Single(runner.Runs);
    }

    [Fact]
    public async Task The_installer_comes_down_in_pieces_over_several_connections_and_is_checked_whole()
    {
        var installer = RandomNumberGenerator.GetBytes(5 * 1024 * 1024 + 12345); // three pieces, the last one short
        Offer("3.2.0", installer);
        source.Pieces = true;

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Equal(0, source.Fetches);
        Assert.Equal([0L, 2097152L, 4194304L], source.Asked.Order());
        Assert.Equal(installer, File.ReadAllBytes(Assert.Single(runner.Runs).Installer));
    }

    [Fact]
    public async Task A_piece_stuck_on_a_slow_connection_is_asked_for_again_on_a_free_one()
    {
        var installer = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);
        Offer("3.2.0", installer);
        source.Pieces = true;
        source.StuckAt = 2097152L;

        var state = await Engine(o => o.RaceAfter = TimeSpan.FromMilliseconds(200)).TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Equal(2, source.Asked.Count(a => a == 2097152L)); // the stuck try, then the one that won
        Assert.Equal(installer, File.ReadAllBytes(Assert.Single(runner.Runs).Installer));
    }

    [Fact]
    public async Task A_source_that_only_hands_over_the_whole_file_is_downloaded_in_one_go()
    {
        Offer("3.2.0", RandomNumberGenerator.GetBytes(3 * 1024 * 1024));

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Equal(1, source.Fetches);
    }

    [Fact]
    public async Task Installing_is_said_with_when_it_began_before_the_installer_is_started()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        var engine = Engine(o => o.Announce = TimeSpan.FromSeconds(2));

        var trying = engine.TryNow(CancellationToken.None);
        // a page that waits for the next step is let go at each one
        while (true)
        {
            var next = engine.Stepped;
            if (engine.State.Status == UpdateStatus.Installing)
            {
                break;
            }
            await next.WaitAsync(TimeSpan.FromSeconds(10));
        }

        // the installer has not been started yet, so every page can still ask
        Assert.Empty(runner.Runs);
        Assert.NotNull(engine.InstallingFor);
        var state = await trying;
        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Single(runner.Runs);
        Assert.True(engine.InstallingFor >= TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task An_install_that_did_not_take_is_said_with_why_before_it_is_offered_again()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        host.Automatic = false;
        var done = new TaskCompletionSource<UpdateState>();
        Engine().InstallNow(done.SetResult);
        Assert.Equal(UpdateStatus.Installing, (await done.Task.WaitAsync(TimeSpan.FromSeconds(10))).Status);
        // Setup could not replace a file and started the old version again
        File.AppendAllText(Path.Combine(folder, "Updates", "update-3.2.0.log"),
            "FAILED: System.IO.IOException: The process cannot access the file 'C:\\Program Files\\Rabbid Lab\\clrjit.dll' because it is being used by another process.\r\n   at System.IO.__Error.WinIOError()\r\nStarted the service again.\r\n");

        // it says what went wrong instead of just offering it again
        var back = Engine();
        back.InUse();
        var state = await back.TryNow(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Equal("Could not install version 3.2.0. The process cannot access the file 'C:\\Program Files\\Rabbid Lab\\clrjit.dll' because it is being used by another process. Click Install now to try again.", state.Message);
        Assert.Single(runner.Runs);

        var again = new TaskCompletionSource<UpdateState>();
        back.InstallNow(again.SetResult);
        await again.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, runner.Runs.Count);
    }

    [Fact]
    public async Task A_download_bigger_than_the_release_is_cut_off_and_nothing_is_run()
    {
        var installer = "pretend installer"u8.ToArray();
        Offer("3.2.0", installer);
        source.Installer = [.. installer, .. new byte[500_000]];

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Contains("larger than the release", state.Message);
        Assert.Empty(runner.Runs);
        Assert.True(new FileInfo(Path.Combine(folder, "Updates", "RabbidLab-Setup-3.2.0.exe.part")).Length <= installer.Length);
    }

    [Fact]
    public async Task The_installer_cannot_be_changed_between_being_checked_and_being_run()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        var runs = new Swapper();

        var state = await Engine(other: runs).TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(runs.Refused); // Windows holds the file for the engine until the installer has started
        }
    }

    [Fact]
    public void Old_installers_and_their_logs_are_deleted_when_it_starts()
    {
        var updates = Path.Combine(folder, "Updates");
        Directory.CreateDirectory(updates);
        string[] kept = ["RabbidLab-Setup-3.1.0.exe", "update-3.1.0.log", "RabbidLab-Setup-3.1.4.exe", "RabbidLab-Setup-3.2.0.exe", "update-3.2.0.log", "last-try.txt", "notes.txt"];
        string[] gone = ["RabbidLab-Setup-3.0.0.exe", "update-3.0.0.log", "RabbidLab-Setup-2.9.0.exe", "RabbidLab-Setup-3.3.0.exe.part"];
        foreach (var name in kept.Concat(gone))
        {
            File.WriteAllText(Path.Combine(updates, name), name == "last-try.txt" ? "3.1.0" : "x");
        }

        Engine().Tidy();

        // the running one (3.1.4), the newest (3.2.0) and the last one tried (3.1.0) stay
        Assert.Equal(kept.Order(), Directory.GetFiles(updates).Select(Path.GetFileName).Order());
    }

    /// <summary>tries to put another file in the installer's place</summary>
    private sealed class Swapper : IInstallerRunner
    {
        public bool Refused { get; private set; }

        public void Run(string installer, string log)
        {
            try
            {
                File.WriteAllText(installer, "something else");
            }
            catch (IOException)
            {
                Refused = true;
            }
        }
    }

    [Fact]
    public void A_test_build_is_older_than_the_release_with_its_number()
    {
        Assert.True(UpdateEngine.Newer("0.4.0", "0.4.0-test"));
        Assert.False(UpdateEngine.Newer("0.4.0", "0.4.0"));
        Assert.True(UpdateEngine.Newer("0.5.0", "0.4.0"));
        Assert.False(UpdateEngine.Newer("0.3.9", "0.4.0-test"));
        Assert.False(UpdateEngine.Newer("not a version", "0.4.0"));
    }

    [Fact]
    public async Task On_its_own_it_downloads_a_signed_release_checks_it_and_runs_its_installer()
    {
        var installer = "pretend installer"u8.ToArray();
        Offer("3.2.0", installer);

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Equal("3.1.4", state.Version); // the host's version, never the engine library's own
        var run = Assert.Single(runner.Runs);
        Assert.Equal(Path.Combine(folder, "Updates", "RabbidLab-Setup-3.2.0.exe"), run.Installer);
        Assert.Equal(installer, File.ReadAllBytes(run.Installer));
        Assert.Equal(Path.Combine(folder, "Updates", "update-3.2.0.log"), run.Log);
        Assert.Equal(new UpdateAttempt("3.2.0", null), Assert.Single(host.Attempts)); // installed by itself: the host hears of it
    }

    [Fact]
    public async Task A_release_the_key_did_not_sign_is_never_downloaded_or_run()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Offer = source.Offer! with { Signature = Convert.ToBase64String(new byte[256]) };

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Current, state.Status);
        Assert.Contains("is not signed with the Rabbid Lab release key", state.Message);
        Assert.Equal(0, source.Fetches);
        Assert.Empty(runner.Runs);
    }

    [Fact]
    public async Task An_earlier_download_that_is_still_exactly_the_release_is_used_without_fetching_it_again()
    {
        var installer = "pretend installer"u8.ToArray();
        Offer("3.2.0", installer);
        Directory.CreateDirectory(Path.Combine(folder, "Updates"));
        File.WriteAllBytes(Path.Combine(folder, "Updates", "RabbidLab-Setup-3.2.0.exe"), installer);

        Assert.Equal(UpdateStatus.Installing, (await Engine().TryNow(CancellationToken.None)).Status);
        Assert.Equal(0, source.Fetches);
        Assert.Single(runner.Runs);
    }

    [Fact]
    public async Task Pages_are_told_whether_someone_chose_the_update_or_it_went_by_itself()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        var itself = Engine();
        Assert.Equal(UpdateStatus.Installing, (await itself.TryNow(CancellationToken.None)).Status);
        Assert.False(itself.Chosen);

        // said straight away, before the download starts
        host.Automatic = false;
        var clicked = Engine();
        var done = new TaskCompletionSource<UpdateState>();
        clicked.InstallNow(done.SetResult);
        Assert.True(clicked.Chosen);
        Assert.Equal(UpdateStatus.Installing, (await done.Task.WaitAsync(TimeSpan.FromSeconds(10))).Status);
        Assert.True(clicked.Chosen);
    }

    [Fact]
    public async Task A_download_that_stalls_ends_with_the_reason_and_nothing_is_run()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Stall = true;

        var state = await Engine(o => o.StallAfter = TimeSpan.FromMilliseconds(200)).TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Contains("the download stalled after", state.Message);
        Assert.Empty(runner.Runs);
        Assert.False(File.Exists(Path.Combine(folder, "Updates", "RabbidLab-Setup-3.2.0.exe")));
        Assert.Contains("stalled", Assert.Single(host.Attempts).Problem);
    }

    [Fact]
    public async Task A_failed_download_keeps_saying_why_word_for_word_until_the_next_try()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Broken = new HttpRequestException("GitHub returned HTTP status 500");
        var engine = Engine();

        var state = await engine.TryNow(CancellationToken.None);
        var later = await engine.TryNow(CancellationToken.None);
        var restarted = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Equal("Could not download version 3.2.0 (GitHub returned HTTP status 500). Rabbid Lab will try again later.", state.Message);
        Assert.Equal(state.Message, later.Message);
        Assert.Equal(
            "Could not install version 3.2.0. Could not download the update (GitHub returned HTTP status 500). Rabbid Lab will try again later.",
            restarted.Message);
        Assert.Equal(1, source.Fetches);
        Assert.Single(host.Attempts);
    }

    [Fact]
    public async Task A_failed_download_promises_no_later_try_when_updates_are_not_automatic()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Broken = new HttpRequestException("GitHub returned HTTP status 500");
        host.Automatic = false;
        var done = new TaskCompletionSource<UpdateState>();

        Engine().InstallNow(done.SetResult);

        var state = await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Could not download version 3.2.0 (GitHub returned HTTP status 500). Click Install now to try again.", state.Message);
    }

    [Fact]
    public async Task A_download_Windows_will_not_save_ends_with_the_reason()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Broken = new UnauthorizedAccessException("Access to the path is denied.");

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Contains("(Access to the path is denied)", state.Message);
    }

    [Fact]
    public async Task A_restart_during_the_download_starts_it_again_right_away()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        source.Stall = true;
        using var stop = new CancellationTokenSource();
        var engine = Engine();
        var stopped = engine.TryNow(stop.Token);
        while (engine.State.Status != UpdateStatus.Downloading)
        {
            await Task.Delay(10);
        }

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        source.Stall = false;
        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Single(runner.Runs);
    }

    [Fact]
    public async Task A_short_outage_while_the_pieces_come_down_does_not_end_the_download()
    {
        var installer = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);
        Offer("3.2.0", installer);
        source.Pieces = true;
        source.Outages = 3;
        var started = DateTime.UtcNow;

        var state = await Engine(options => options.RetryPieceAfter = TimeSpan.FromMilliseconds(100)).TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Installing, state.Status);
        Assert.Equal(installer, File.ReadAllBytes(Assert.Single(runner.Runs).Installer));
        Assert.True(DateTime.UtcNow - started > TimeSpan.FromMilliseconds(600), "each try waits longer than the one before");
    }

    [Fact]
    public async Task A_piece_that_stalls_ends_with_that_as_the_reason()
    {
        Offer("3.2.0", RandomNumberGenerator.GetBytes(3 * 1024 * 1024));
        source.Pieces = true;
        source.Stall = true;

        var state = await Engine(options => options.StallAfter = TimeSpan.FromMilliseconds(50)).TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Contains("the download stalled after 0.0 MB of 3.0", state.Message);
    }

    [Fact]
    public async Task An_installer_Windows_will_not_run_says_why_then_and_while_it_waits_to_try_again()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        const string why = "Microsoft Defender blocked its installer with an attack surface reduction rule.";
        runner.Refuse = new InstallerBlockedException(why, new System.ComponentModel.Win32Exception(5));
        var engine = Engine();

        var state = await engine.TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Equal($"Could not install version 3.2.0. {why} Rabbid Lab will try again later.", state.Message);
        Assert.Equal(new UpdateAttempt("3.2.0", why), Assert.Single(host.Attempts)); // not recorded as installed
        // Setup never ran, so the engine writes it
        Assert.Contains($"FAILED: {why}", File.ReadAllText(Path.Combine(folder, "Updates", "update-3.2.0.log")));
        // not tried again yet, and still saying why, after a restart too
        var later = await engine.TryNow(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, later.Status);
        Assert.Equal(state.Message, later.Message);
        Assert.Equal(state.Message, (await Engine().TryNow(CancellationToken.None)).Message);
        Assert.Single(host.Attempts);
    }

    [Fact]
    public async Task An_installation_that_failed_says_what_Setup_wrote_in_its_log()
    {
        Offer("3.2.0", "pretend installer"u8.ToArray());
        var updates = Path.Combine(folder, "Updates");
        Directory.CreateDirectory(updates);
        File.WriteAllText(Path.Combine(updates, "last-try.txt"), "3.2.0");
        File.WriteAllText(Path.Combine(updates, "update-3.2.0.log"), "2026-10-28 14:01:00  --- Rabbid Lab 3.2.0 setup\r\n"
            + "2026-10-28 14:01:09  FAILED: System.InvalidOperationException: The Rabbid Lab service started but is not responding on port 8444.\r\n"
            + "   at RabbidLab.Setup.Engine.StartService()\r\n");

        var state = await Engine().TryNow(CancellationToken.None); // started again, as the old version

        Assert.Equal(UpdateStatus.Failed, state.Status);
        Assert.Equal("Could not install version 3.2.0. The Rabbid Lab service started but is not responding on port 8444. Rabbid Lab will try again later.", state.Message);
        Assert.Empty(runner.Runs);
    }

    [Fact]
    public async Task In_Docker_a_newer_version_is_only_offered_with_how_to_update()
    {
        host.CanInstall = false;
        source.Offer = new UpdateOffer("3.2.0", 0, "", "", null);

        var state = await Engine().TryNow(CancellationToken.None);

        Assert.Equal(UpdateStatus.Available, state.Status);
        Assert.Contains("docker compose up -d --build", state.Message);
        Assert.Equal(0, source.Fetches);
        Assert.Empty(runner.Runs);
    }

    [Fact]
    public void The_console_tells_the_engine_the_version_built_into_it()
    {
        // the library's own version is 1.0.0, a server that compared with that would update forever
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Src", "RabbidLab.Server", "RabbidLab.Server.csproj")))
        {
            root = root.Parent;
        }
        Assert.NotNull(root);
        var project = File.ReadAllText(Path.Combine(root.FullName, "Src", "RabbidLab.Server", "RabbidLab.Server.csproj"));
        var version = Regex.Match(project, "<Version>(.+?)</Version>").Groups[1].Value;
        Assert.Equal(version, Product.Version);

        var data = Path.Combine(folder, "console");
        Directory.CreateDirectory(data);
        using var app = new TestApp(data);
        Assert.Equal(version, app.Services.GetRequiredService<UpdateEngine>().State.Version);
    }

    private sealed class Source : IUpdateSource
    {
        public UpdateOffer? Offer { get; set; }

        public byte[] Installer { get; set; } = [];

        public bool Stall { get; set; }

        public int Fetches { get; private set; }

        public DateTime? CheckedAt => DateTime.UtcNow;

        public string? Problem => null;

        public Task Check(CancellationToken cancel) => Task.CompletedTask;

        public async Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel)
        {
            Fetches++;
            if (Broken is not null)
            {
                throw Broken;
            }

            await using Stream body = Stall ? new StalledStream() : new MemoryStream(Installer);
            await read(body, cancel);
        }

        /// <summary>hands over pieces as GitHub does, otherwise only the whole file</summary>
        public bool Pieces { get; set; }

        /// <summary>where the piece starts whose first try never sends a byte</summary>
        public long? StuckAt { get; set; }

        /// <summary>every download ends with it</summary>
        public Exception? Broken { get; set; }

        /// <summary>how often each piece fails before it comes down</summary>
        public int Outages { get; set; }

        /// <summary>the pieces asked for, by where each starts</summary>
        public List<long> Asked { get; } = [];

        public async Task<bool> FetchPiece(UpdateOffer offer, long from, long to, Func<Stream, CancellationToken, Task> read, CancellationToken cancel)
        {
            if (!Pieces)
            {
                return false;
            }
            bool stuck;
            bool isOut;
            lock (Asked)
            {
                stuck = from == StuckAt && !Asked.Contains(from);
                isOut = Asked.Count(start => start == from) < Outages;
                Asked.Add(from);
            }

            if (isOut)
            {
                throw new HttpRequestException("the connection was closed");
            }

            await using Stream body = stuck || Stall ? new StalledStream() : new MemoryStream(Installer, (int) from, (int) (to - from + 1));
            await read(body, cancel);
            return true;
        }
    }

    private sealed class Host(string folder) : IUpdateHost
    {
        public List<UpdateAttempt> Attempts { get; } = [];

        public string Version => "3.1.4";

        public string Folder => folder;

        public bool CanInstall { get; set; } = true;

        public bool Automatic { get; set; } = true;

        public string ProductName { get; set; } = "Rabbid Lab";

        public void Record(UpdateAttempt attempt) => Attempts.Add(attempt);
    }

    /// <summary>a download that never sends another byte</summary>
    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
