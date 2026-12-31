// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Install;
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Releases;
using Nx.Install.Infrastructure.Storage;
using Nx.Install.Infrastructure.Windows;
using Nx.Install.Presentation;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class InstallerRulesTests
{
    private static readonly BrandInstallProfile s_brand = BrandInstallProfile.FromCurrentBrand();

    // Each code answers one run of msiexec; the last one answers every run after it.
    [Theory]
    [InlineData(new[] { 1618, 1618, 0 }, true, 3, 4)]
    [InlineData(new[] { 1618, 3010 }, true, 2, 2)]
    [InlineData(new[] { 1618 }, false, 31, 60)]
    [InlineData(new[] { 1603 }, false, 1, 0)]
    public void MsiRemoval_WaitsForABusyWindowsInstallerAndForNothingElse(int[] codes, bool removed, int runs, int seconds)
    {
        FakeTimeProvider time = new();
        long started = time.GetTimestamp();
        int ran = 0;

        Exception? failure = Record.Exception(() => MsiRemoval.Run(() => codes[Math.Min(ran++, codes.Length - 1)], time, time.Advance));

        Assert.Equal(removed, failure is null);
        Assert.Equal(removed ? null : typeof(InvalidOperationException), failure?.GetType());
        Assert.Equal(runs, ran);
        Assert.Equal(TimeSpan.FromSeconds(seconds), time.GetElapsedTime(started));
    }

    [Fact]
    public void Command_ReadsBackWhatItWrites()
    {
        InstallCommand command = new(InstallOperation.ApplyStaged)
        {
            Silent = true,
            Worker = true,
            FromTemp = true,
            DesktopShortcut = false,
            StartMenuShortcut = false,
            PipeName = "ppn-install-x",
            TargetVersion = "1.2.3",
            StagedZipPath = @"C:\Users\a b\updates\",
            WaitPid = 42,
        };

        Assert.Equal(command, InstallCommand.Parse(Split(command.ToArguments())));
        foreach (InstallOperation operation in Enum.GetValues<InstallOperation>())
        {
            Assert.Equal(new InstallCommand(operation), InstallCommand.Parse(Split(new InstallCommand(operation).ToArguments())));
        }
    }

    [Fact]
    public void Command_IgnoresAFolderOrAScopeNamedOnTheCommandLine()
    {
        InstallCommand command = InstallCommand.Parse(["--install", "--install-dir", @"C:\Elsewhere", "--machine-scope", "0", "--version", "2.0.0"]);

        Assert.Equal(new InstallCommand(InstallOperation.Install) { TargetVersion = "2.0.0" }, command);
    }

    [Fact]
    public void Locations_PutTheAppInProgramFilesAndTheDataInTheUsersFolder()
    {
        InstallLocations at = new(s_brand, "pf", "lad");

        Assert.Equal(Path.Combine("pf", s_brand.AssemblyName), at.InstallDirectory);
        Assert.Equal(Path.Combine("pf", s_brand.AssemblyName + " Setup", s_brand.InstallerExecutableFileName), at.SetupInstallerPath);
        Assert.Equal(Path.Combine("pf", s_brand.AssemblyName + ".work"), at.WorkDirectory);
        Assert.Equal(Path.Combine("lad", "Programs", s_brand.AssemblyName), at.EarlierUserDirectory);
        Assert.Equal(Path.Combine("lad", s_brand.StorageCompany, s_brand.StorageProduct), at.UserDataDirectory);
        Assert.True(InstallLocations.IsInside(at.InstallerPath, at.InstallDirectory));
        Assert.False(InstallLocations.IsInside(at.SetupInstallerPath, at.InstallDirectory));
    }

    [Theory]
    [InlineData("--worker --silent", "installed", true, StartupKind.Worker)]
    [InlineData("--silent", "download", true, StartupKind.Silent)]
    [InlineData("--silent", "download", false, StartupKind.RefuseSilent)]
    [InlineData("--uninstall", "installed", false, StartupKind.Relocate)]
    [InlineData("--uninstall", "setup", false, StartupKind.Relocate)]
    [InlineData("--uninstall --from-temp", "installed", false, StartupKind.Window)]
    [InlineData("--uninstall", "download", false, StartupKind.Window)]
    [InlineData("--apply-staged", "installed", false, StartupKind.Window)]
    public void Route_DependsOnTheCommandThePlaceAndTheRights(string line, string from, bool elevated, StartupKind expected)
    {
        ArgumentNullException.ThrowIfNull(line);
        InstallLocations at = new(s_brand, "pf", "lad");
        string self = from == "installed" ? at.InstallerPath : from == "setup" ? at.SetupInstallerPath : Path.Combine("downloads", "setup.exe");

        Assert.Equal(expected, StartupRoute.Decide(InstallCommand.Parse(line.Split(' ')), at, self, elevated));
    }

    // The window of an uninstaller leaves either setup folder, so that nothing of it keeps the folder.
    [Fact]
    public void Route_RelocatesAnUninstallerFromTheOtherSetupFolderToo()
    {
        InstallLocations at = new(s_brand, "pf", "lad", "pf86");

        Assert.Equal(StartupKind.Relocate, StartupRoute.Decide(new InstallCommand(InstallOperation.Uninstall), at, at.OtherSetupInstallerPath, elevated: false));
        Assert.Null(new InstallLocations(s_brand, "pf", "lad").OtherSetupDirectory);
    }

    [Theory]
    [InlineData(6, 3, 9600, true)]
    [InlineData(10, 0, 10240, true)]
    [InlineData(10, 0, 10586, true)]
    [InlineData(10, 0, 14392, true)]
    [InlineData(10, 0, 14393, false)]
    [InlineData(10, 0, 17763, false)]
    [InlineData(10, 0, 22631, false)]
    public void Floor_RefusesEveryInstallBelowBuild14393AndNeverAnUninstall(int major, int minor, int build, bool refused)
    {
        Version windows = new(major, minor, build);

        Assert.Equal(refused, WindowsFloor.Refuses(InstallOperation.Install, windows));
        Assert.Equal(refused, WindowsFloor.Refuses(InstallOperation.ApplyStaged, windows));
        Assert.False(WindowsFloor.Refuses(InstallOperation.Uninstall, windows));
    }

    [Theory]
    [InlineData(true, "Máy này dùng Windows quá cũ nên không cài được Acme. Cần Windows 10 phiên bản 1607 trở lên. Hãy cập nhật Windows hoặc dùng máy khác.")]
    [InlineData(false, "This computer's Windows is too old for Acme. Windows 10 version 1607 or later is needed. Update Windows or use another computer.")]
    public void Floor_IsSaidInTheWordsDecided(bool vietnamese, string expected) =>
        Assert.Equal(expected, new SetupStrings(vietnamese, "Acme").TooOld());

    [Theory]
    [InlineData(InstallOperation.ApplyStaged, "tell,wait 7,start")]
    [InlineData(InstallOperation.Install, "tell")]
    public async Task RefusedSetup_SaysWhy_AndAnUpdateStartsTheAppAgain(InstallOperation operation, string steps)
    {
        List<string> done = [];

        int result = await WindowStartup.TellAndStartAgainAsync(
            new InstallCommand(operation) { WaitPid = 7 },
            "too old",
            _ => done.Add("tell"),
            pid =>
            {
                done.Add($"wait {pid}");
                return Task.CompletedTask;
            },
            () =>
            {
                done.Add("start");
                return Task.CompletedTask;
            }).ConfigureAwait(true);

        Assert.Equal((1, steps), (result, string.Join(',', done)));
    }

    // Fixed here and in scripts/build-windows-msi.ps1: another value would leave earlier installations behind.
    [Theory]
    [InlineData("nx", "23254d87-b1e0-3c4f-8756-6541bd14978b")]
    [InlineData("sto", "f5f95a42-1a03-014d-b0a9-7ea47875d1a7")]
    public void MsiUpgradeCode_OfABrandNeverChanges(string slug, string code) =>
        Assert.Equal(Guid.Parse(code), MsiIdentity.UpgradeCode(slug));

    [Fact]
    public void DeletingEntryByEntry_NeverGoesThroughALink()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-links-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(root, "outside");
        string installation = Path.Combine(root, "installation");
        _ = Directory.CreateDirectory(outside);
        _ = Directory.CreateDirectory(installation);
        string kept = Path.Combine(outside, "kept.txt");
        File.WriteAllText(kept, "not the installation's");
        string link = Path.Combine(installation, "link");
        _ = Directory.CreateSymbolicLink(link, outside);
        try
        {
            // The link itself as the folder that would not go, then the folder that holds it.
            DirectorySwapper.DeleteEntryByEntry(link, static _ => { });
            Assert.True(File.Exists(kept));

            DirectorySwapper.DeleteEntryByEntry(installation, static _ => { });

            Assert.True(File.Exists(kept));
            Assert.False(Directory.Exists(link));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(InstallOperation.ApplyStaged, 1, "show,tell,wait 7,start")]
    [InlineData(InstallOperation.Install, 0, "show")]
    public async Task SecondSetupWindow_ShowsTheOpenOne_AndAnUpdateSaysSoAndStartsTheAppAgain(InstallOperation operation, int code, string steps)
    {
        List<string> done = [];

        int result = await WindowStartup.SecondAsync(
            new InstallCommand(operation) { WaitPid = 7 },
            new SetupStrings(vietnamese: false, "Acme"),
            _ => done.Add("tell"),
            () => done.Add("show"),
            pid =>
            {
                done.Add($"wait {pid}");
                return Task.CompletedTask;
            },
            () =>
            {
                done.Add("start");
                return Task.CompletedTask;
            }).ConfigureAwait(true);

        Assert.Equal((code, steps), (result, string.Join(',', done)));
    }

    [Theory]
    [InlineData("terms.txt", false, "terms.txt", true, 0)]
    [InlineData("Nx.exe", false, "Nx.exe", false, 0)]
    [InlineData("terms.txt", true, "explorer.exe", false, 1)]
    [InlineData("Nx.exe", true, "explorer.exe", false, 1)]
    public void Launch_FromAnElevatedProcessGoesThroughTheShell(string target, bool elevated, string program, bool shell, int arguments)
    {
        System.Diagnostics.ProcessStartInfo start =
            RestartManagerProcessController.BuildLaunch(Path.Combine("app", target), elevated, "windows");

        // The shell's launcher stands in the Windows directory, so that it does not keep the app's folder.
        Assert.Equal(
            (program, shell, arguments, elevated ? "windows" : "app"),
            (Path.GetFileName(start.FileName), start.UseShellExecute, start.ArgumentList.Count, start.WorkingDirectory));
    }

    [Fact]
    public void Terms_AreOpenedThroughTheSameDoorAsTheApp()
    {
        using InstallerMachine machine = new();
        SetupActions actions = new(
            machine.Brand,
            machine.Locations,
            new CachingReleaseCatalog(machine),
            machine,
            machine,
            new UserCleanup(machine.Brand, machine.Locations, machine, machine, machine, machine, selfPath: null),
            static (_, _) => null,
            static (_, _, _) => -1);

        actions.ShowTerms();

        Assert.Contains(machine.Calls, static c => c.StartsWith("launch ", StringComparison.Ordinal) && c.Contains("-terms.txt", StringComparison.Ordinal));
    }

    // The window's own file may be gone after a success, so from then on it asks for the installer beside the app.
    [Fact]
    public async Task Window_AsksForTheInstallerBesideTheAppOnlyAfterASuccess()
    {
        using InstallerMachine machine = new();
        List<bool> asked = [];
        bool fail = true;
        HeardByWindow window = new();
        SetupActions actions = new(
            machine.Brand,
            machine.Locations,
            new CachingReleaseCatalog(machine),
            machine,
            machine,
            new UserCleanup(machine.Brand, machine.Locations, machine, machine, machine, machine, selfPath: null),
            (arguments, afterSuccess) =>
            {
                asked.Add(afterSuccess);
                InstallCommand served = InstallCommand.Parse(arguments.Split(' '));
                served = served with { PipeName = served.PipeName!.Trim('"') };
                return new ServedWorker(Task.Run(() => WorkerChannel.ServeAsync(
                    served,
                    async (progress, _, _) =>
                    {
                        // A real worker is another process and takes its time. This one stays until the window hears it,
                        // or it could end before the window saw it connect.
                        progress.Report(new InstallProgress(InstallStage.Downloading, 0));
                        await window.NextAsync().ConfigureAwait(false);
                        if (fail)
                        {
                            throw new InstallFailedException(InstallFailure.Network);
                        }
                    },
                    static () => false)));
            },
            static (_, _, _) => -1);
        InstallCommand install = new(InstallOperation.Install);
        Task Run() => actions.RunAsync(install, deleteData: false, window, CancellationToken.None);

        _ = await Assert.ThrowsAsync<InstallFailedException>(Run).ConfigureAwait(true);
        fail = false;
        await Run().ConfigureAwait(true);
        await Run().ConfigureAwait(true);

        Assert.Equal([false, false, true], asked);
    }

    private sealed class HeardByWindow : IProgress<InstallProgress>
    {
        private readonly Channel<InstallProgress> _heard = Channel.CreateUnbounded<InstallProgress>();

        public void Report(InstallProgress value) => _ = _heard.Writer.TryWrite(value);

        public Task NextAsync() => _heard.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class ServedWorker(Task<int> exit) : IWorkerProcess
    {
        public Task<int> WaitForExitAsync() => exit;

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Restore_MakesTheFolderWhatItWas_AndKeepsTheCopy()
    {
        using InstallerMachine machine = new();
        string backup = Path.Combine(machine.Root, "backup");
        string target = Path.Combine(machine.Root, "target");
        _ = machine.Write("backup/app.exe", "old");
        _ = machine.Write("backup/sub/kept.dll", "same");
        _ = machine.Write("target/app.exe", "new");
        _ = machine.Write("target/sub/kept.dll", "same");
        _ = machine.Write("target/added/new.dll", "new");

        Assert.True(DirectorySwapper.TryRestore(backup, target, Path.Combine(machine.Root, "aside")));

        Assert.Equal("old", File.ReadAllText(Path.Combine(target, "app.exe")));
        Assert.Equal("same", File.ReadAllText(Path.Combine(target, "sub", "kept.dll")));
        Assert.False(Directory.Exists(Path.Combine(target, "added")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(backup, "app.exe")));
    }

    [Fact]
    public void Restore_WithoutACopy_TakesNothingAway()
    {
        using InstallerMachine machine = new();
        string app = machine.Write("target/app.exe", "new");

        Assert.False(DirectorySwapper.TryRestore(Path.Combine(machine.Root, "no-copy"), Path.GetDirectoryName(app)!, Path.Combine(machine.Root, "aside")));

        Assert.True(File.Exists(app));
    }

    [Fact]
    public void WindowStart_ThatFailsIsToldToTheUser()
    {
        List<string> told = [];
        SetupStrings english = new(vietnamese: false, "Acme");

        int failed = WindowStartup.Run(static () => throw new InvalidOperationException("no window"), english, told.Add);
        int opened = WindowStartup.Run(static () => 0, english, told.Add);

        Assert.Equal((1, 0), (failed, opened));
        Assert.Equal(["The setup window cannot open: no window"], told);
    }

    [Fact]
    public void Terms_AreEnglishNameTheBrandAndItsFoldersAndShowNoMarkup()
    {
        string terms = LegalTerms.Render(s_brand with { DisplayName = "Acme Chat", AssemblyName = "Acme", StorageCompany = "AcmeCo", StorageProduct = "Talk" });

        Assert.Contains("Acme Chat", terms, StringComparison.Ordinal);
        Assert.Contains(@"%ProgramFiles%\Acme", terms, StringComparison.Ordinal);
        Assert.Contains(@"%LocalAppData%\AcmeCo\Talk", terms, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", terms, StringComparison.Ordinal);
        Assert.DoesNotContain("# ", terms, StringComparison.Ordinal);
        Assert.DoesNotContain("====", terms, StringComparison.Ordinal);
        Assert.DoesNotContain("Điều", terms, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_WithoutANameIsTheNewestStableAndANameMayCarryItsV()
    {
        ReleasePackage[] releases = [Release("2.0.0-rc.1", prerelease: true), Release("1.5.0"), Release("v1.4.0")];

        Assert.Same(releases[1], ReleaseChoice.Select(releases, version: null));
        Assert.Same(releases[2], ReleaseChoice.Select(releases, " 1.4.0 "));
        Assert.Same(releases[1], ReleaseChoice.Select(releases, "v1.5.0"));
        Assert.Same(releases[0], ReleaseChoice.Select([releases[0]], version: null));
        InstallFailedException missing = Assert.Throws<InstallFailedException>(() => ReleaseChoice.Select(releases, "3.0.0"));
        Assert.Equal((InstallFailure.VersionNotOffered, "3.0.0"), (missing.Failure, missing.Message));
        Assert.Equal(InstallFailure.NoPackage, Assert.Throws<InstallFailedException>(() => ReleaseChoice.Select([], null)).Failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Strings_AreShortAndWithoutParentheses(bool vietnamese)
    {
        SetupStrings strings = new(vietnamese, "Acme");
        List<string> texts =
        [
            .. typeof(SetupStrings).GetProperties(BindingFlags.Instance | BindingFlags.NonPublic).Select(p => (string)p.GetValue(strings)!),
            strings.Folder("x"),
            strings.FinishText("1.0"),
            .. Enum.GetValues<InstallStage>().Select(s => strings.Stage(new InstallProgress(s, 0))),
            .. Enum.GetValues<InstallFailure>().Select(f => strings.Error(new InstallFailedException(f, "x"))),
        ];

        Assert.All(texts, text =>
        {
            Assert.NotEmpty(text);
            Assert.DoesNotContain('(', text);
            Assert.InRange(text.Length, 1, 90);
        });
        Assert.NotEqual(new SetupStrings(!vietnamese, "Acme").Next, strings.Next);
    }

    [Theory]
    [InlineData(0x042A, true)]
    [InlineData(0x0409, false)]
    public void Language_OfWindowsPreselectsVietnameseOnlyForVietnamese(int langId, bool vietnamese) =>
        Assert.Equal(vietnamese, SetupStrings.IsVietnameseLanguage((ushort)langId));

    [Fact]
    public void Theme_TakesTheBrandColourAndKeepsItVisibleInBothModes()
    {
        SetupTheme light = SetupTheme.Create(dark: false, "#255d52");
        SetupTheme dark = SetupTheme.Create(dark: true, "#255d52");

        Assert.Equal(0x00525D25u, light.Accent);
        Assert.NotEqual(light.Accent, dark.Accent);
        Assert.NotEqual(light.Surface, dark.Surface);
        Assert.NotEqual(light.Ink, dark.Ink);
        Assert.NotEqual(0x00F0F0F0u, SetupTheme.Create(dark: false, "#f0f0f0").Accent);
    }

    [Fact]
    public async Task CachingCatalog_KeepsAListThatIsNotEmptyUntilAskedAgainAndKeepsNoFailure()
    {
        CountingCatalog inner = new() { Fails = true };
        CachingReleaseCatalog catalog = new(inner);

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => catalog.ListAvailableAsync(s_brand, CancellationToken.None)).ConfigureAwait(true);
        inner.Fails = false;
        _ = await catalog.ListAvailableAsync(s_brand, CancellationToken.None).ConfigureAwait(true);
        _ = await catalog.ListAvailableAsync(s_brand, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, inner.Calls);

        catalog.Invalidate();
        _ = await catalog.ListAvailableAsync(s_brand, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(3, inner.Calls);
    }

    [Fact]
    public async Task Catalogs_WithoutAManifestListEveryGitHubReleaseWithADigestOnce()
    {
        BrandInstallProfile brand = s_brand with { ReleasePublicKeySpkiBase64 = string.Empty };
        string asset = $"{brand.AssemblyName}-x-windows-x64.zip";
        string arm = $"{brand.AssemblyName}-x-windows-arm64.zip";
        static GitHubReleaseItem Item(string tag, string digest, params string[] names) => new()
        {
            TagName = tag,
            Assets = [.. names.Select(n => new GitHubReleaseAsset { Name = n, BrowserDownloadUrl = "https://github.com/a/" + tag, Size = 10, Digest = digest })],
        };
        string digest = "sha256:" + new string('a', 64);
        using GitHubOnly handler = new(JsonSerializer.Serialize(new[]
        {
            Item("v0.0.7", digest, asset, arm),
            Item("v0.0.7", digest, asset, arm),
            Item("v0.0.6", digest, asset, arm),
            Item("v0.0.5", string.Empty, asset, arm),
        }));
        using HttpClient client = new(handler);
        FallbackReleaseCatalog catalog = new(new ManifestReleaseCatalog(client), new GitHubReleasesApiCatalog(client));

        IReadOnlyList<ReleasePackage> offered = await catalog.ListAvailableAsync(brand, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(["0.0.7", "0.0.6"], offered.Select(static r => r.Version));
        Assert.Contains("per_page=100", handler.Asked, StringComparison.Ordinal);
    }

    [Fact]
    public void GitHubReleases_GiveAThirtyTwoBitInstallerTheX86ArchiveAndNoOther()
    {
        string digest = "sha256:" + new string('a', 64);
        GitHubReleaseItem Item(string tag, params string[] targets) => new()
        {
            TagName = tag,
            Assets = [.. targets.Select(t => new GitHubReleaseAsset
            {
                Name = $"{s_brand.AssemblyName}-{tag}-windows-{t}.zip",
                BrowserDownloadUrl = $"https://github.com/a/{tag}/{t}",
                Size = 10,
                Digest = digest,
            })],
        };
        string json = JsonSerializer.Serialize(new[] { Item("v2.0.0", "x64", "arm64"), Item("v1.0.0", "x64", "x86") });

        IReadOnlyList<ReleasePackage> offered = GitHubReleasesApiCatalog.ParseAvailableReleases(json, s_brand.AssemblyName, Architecture.X86);

        ReleasePackage only = Assert.Single(offered);
        Assert.Equal(("1.0.0", "https://github.com/a/v1.0.0/x86"), (only.Version, only.Artifact.Url));
        Assert.Empty(GitHubReleasesApiCatalog.ParseAvailableReleases(
            JsonSerializer.Serialize(new[] { Item("v2.0.0", "x64", "arm64") }), s_brand.AssemblyName, Architecture.X86));
    }

    // Each edition sees its own entry in its own view and the other edition's in the other one.
    [Theory]
    [InlineData(InstallOperation.Install, true, false, true, true)]
    [InlineData(InstallOperation.ApplyStaged, true, false, true, true)]
    [InlineData(InstallOperation.Uninstall, true, false, true, false)]
    [InlineData(InstallOperation.Install, true, false, false, false)]
    [InlineData(InstallOperation.Install, true, true, false, false)]
    [InlineData(InstallOperation.Install, true, true, true, false)]
    // A 32-bit Windows has one view: its own entry is found in both.
    [InlineData(InstallOperation.Install, false, true, true, false)]
    [InlineData(InstallOperation.ApplyStaged, false, true, true, false)]
    [InlineData(InstallOperation.Install, false, false, true, false)]
    public void Editions_NeverStandBesideEachOther(InstallOperation operation, bool windows64, bool own, bool other, bool refused) =>
        Assert.Equal(refused, EditionRule.Refuses(operation, windows64, own, other));

    [Fact]
    public async Task Catalogs_WithNothingPublished_SayThatThereIsNoPackage()
    {
        using GitHubOnly handler = new("[]");
        using HttpClient client = new(handler);
        FallbackReleaseCatalog catalog = new(new ManifestReleaseCatalog(client), new GitHubReleasesApiCatalog(client));

        InstallFailedException none = await Assert.ThrowsAsync<InstallFailedException>(
            () => catalog.ListAvailableAsync(s_brand with { ReleasePublicKeySpkiBase64 = string.Empty }, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(InstallFailure.NoPackage, none.Failure);
    }

    [Fact]
    public async Task Catalogs_ThatTimeOut_FailAsRequestsButACancelledOneStaysCancelled()
    {
        BrandInstallProfile brand = s_brand with { ReleasePublicKeySpkiBase64 = string.Empty };
        using TimingOutHandler handler = new();
        using HttpClient client = new(handler);
        IReleaseCatalog[] catalogs = [new ManifestReleaseCatalog(client), new GitHubReleasesApiCatalog(client)];
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync().ConfigureAwait(true);

        foreach (IReleaseCatalog catalog in catalogs)
        {
            _ = await Assert.ThrowsAsync<HttpRequestException>(() => catalog.ListAvailableAsync(brand, CancellationToken.None)).ConfigureAwait(true);
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => catalog.ListAvailableAsync(brand, cancelled.Token)).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("http://releases.example.com", "", "Invalid release channel URL.")]
    [InlineData("https://releases.example.com", "a-public-key", "Manifest signature is missing.")]
    public async Task ManifestCatalog_RefusesAChannelItCannotTrust(string baseUrl, string publicKey, string reason)
    {
        BrandInstallProfile brand = s_brand with { ReleaseBaseUrl = baseUrl, ReleasePublicKeySpkiBase64 = publicKey };
        ReleaseChannelManifest manifest = new() { SchemaVersion = 1, Brand = brand.Slug, Version = "1.0.0" };
        manifest.Artifacts["win-x64"] = new ReleaseArtifactEntry { Url = "https://releases.example.com/app.zip", Sha256 = new string('a', 64), SizeBytes = 1 };
        using GitHubOnly handler = new("[]", JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest));
        using HttpClient client = new(handler);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ManifestReleaseCatalog(client).ListAvailableAsync(brand, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(reason, refused.Message);
    }

    private static ReleasePackage Release(string version, bool prerelease = false) =>
        new(version, "stable", prerelease, string.Empty, new ReleaseArtifactEntry());

    // As CommandLineToArgvW splits a line with quoted values.
    private static List<string> Split(string line)
    {
        List<string> args = [];
        StringBuilder current = new();
        bool quoted = false;
        int slashes = 0;
        foreach (char c in line + " ")
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            _ = current.Append('\\', c == '"' ? slashes / 2 : slashes);
            bool literalQuote = c == '"' && slashes % 2 == 1;
            slashes = 0;
            if (c == '"' && !literalQuote)
            {
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted)
            {
                if (current.Length > 0)
                {
                    args.Add(current.ToString());
                    _ = current.Clear();
                }
            }
            else
            {
                _ = current.Append(c);
            }
        }

        return args;
    }

    private sealed class CountingCatalog : IReleaseCatalog
    {
        public int Calls { get; private set; }

        public bool Fails { get; set; }

        public Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
        {
            this.Calls++;
            return this.Fails
                ? Task.FromException<IReadOnlyList<ReleasePackage>>(new HttpRequestException("down"))
                : Task.FromResult<IReadOnlyList<ReleasePackage>>([Release("1.0.0")]);
        }
    }

    private sealed class GitHubOnly(string releases, string? manifest = null) : HttpMessageHandler
    {
        public string Asked { get; private set; } = string.Empty;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host == "api.github.com")
            {
                this.Asked = request.RequestUri.AbsoluteUri;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(releases) });
            }

            return Task.FromResult(manifest is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifest) });
        }
    }
}
