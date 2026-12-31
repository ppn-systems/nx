// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The jobs CI runs for a change, that the tests of a folder run when it changes, and what stands for the publishes it no longer runs on their own: the image builds
/// of the smoke tests publish every Native AOT project.
/// </summary>
public sealed partial class CiChangeFlagTests
{
    private const string Bake = "tests/deploy/satellite-smoke.hcl";
    private static readonly string[] s_publishedFolders = ["server", "satellites"];
    private static readonly string[] s_linkingItems = ["Compile", "Content", "None", "EmbeddedResource", "AvaloniaResource"];

    /// <summary>A change that can break a publish runs the image build of what it can break.</summary>
    [Theory]
    [InlineData("contracts/Nx.Contracts.Common/A.cs", true, true)]
    [InlineData("server/Nx.Host/A.cs", true, true)]
    [InlineData("satellites/Nx.FCM/A.cs", false, true)]
    [InlineData("Directory.Build.props", true, true)]
    [InlineData("global.json", true, true)]
    [InlineData(".editorconfig", true, true)]
    [InlineData("ui/Nx.UI.Core/.editorconfig", true, true)]
    [InlineData("app/Nx.Desktop/Nx.Desktop.csproj", true, true)]
    [InlineData(".github/actions/setup-dotnet/action.yml", true, true)]
    [InlineData("tests/deploy/satellite-smoke.hcl", false, true)]
    [InlineData("tests/deploy/satellite-smoke.sh", false, true)]
    [InlineData("tests/deploy/host-smoke.sh", true, false)]
    [InlineData("ui/Nx.UI.Components/A.axaml", false, false)]
    public async Task AChangeRunsTheImageBuildsItCanBreak(string path, bool host, bool satellites)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path).ConfigureAwait(true);

        Assert.Equal((path, host, satellites), (path, flags["smoke"] == "true", flags["satellite_smoke"] == "true"));
    }

    /// <summary>The installer is checked on Windows for what it is made of, and for nothing else.</summary>
    [Theory]
    [InlineData("installer/Nx.Install/Program.cs", "true")]
    [InlineData("installer/msi/Package.wxs", "true")]
    [InlineData("scripts/test-windows-installer.ps1", "true")]
    [InlineData("scripts/build-windows-msi.ps1", "true")]
    [InlineData("app/Nx.Shell/Updates/DesktopAppUpdateService.cs", "true")]
    [InlineData("brands/Brand.props", "true")]
    [InlineData("ui/Nx.UI.Core/Updates/VerifiedArtifactDownloader.cs", "true")]
    [InlineData("ui/Nx.UI.Core/Branding/ClientBrand.cs", "true")]
    [InlineData("Directory.Build.props", "true")]
    [InlineData("Directory.Packages.props", "true")]
    [InlineData("app/Nx.Desktop/Program.cs", "true")]
    [InlineData("app/Nx.Desktop/Windows.x86.targets", "true")]
    [InlineData("app/Nx.Shell/Platform/SingleInstance.cs", "true")]
    [InlineData("ui/Nx.UI.Core/Platform/A.cs", "true")]
    [InlineData("global.json", "true")]
    [InlineData(".github/workflows/packages.yml", "true")]
    [InlineData("scripts/publish-windows.ps1", "true")]
    [InlineData("scripts/pack-windows.ps1", "true")]
    [InlineData("scripts/windows-common.ps1", "true")]
    [InlineData("scripts/check-windows-imports.cs", "true")]
    [InlineData("scripts/check-windows-imports.exceptions.txt", "true")]
    [InlineData("scripts/test-windows-x86.ps1", "true")]
    [InlineData("scripts/release.sh", "false")]
    [InlineData("app/Nx.Android/A.cs", "false")]
    [InlineData("ui/Nx.UI.Core/Theme.cs", "false")]
    [InlineData("app/Nx.Shell/ShellApplication.cs", "false")]
    [InlineData("server/Nx.Host/A.cs", "false")]
    public async Task TheInstallerCheckRunsForTheInstallerItsScriptsItsBrandsAndTheUpdateCode(string path, string installer)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path).ConfigureAwait(true);

        Assert.Equal((path, installer), (path, flags["installer"]));
    }

    /// <summary>
    /// The head is compiled once: by the emulator job when it runs, else by the compile-only job. A run by hand needs no
    /// Mac: the iOS head is built by a workflow of its own.
    /// </summary>
    [Theory]
    [InlineData("pull_request", "ui/Nx.UI.Components/A.axaml", "false", "true")]
    [InlineData("pull_request", "app/Nx.Android/A.cs", "true", "false")]
    [InlineData("pull_request", "server/Nx.Host/A.cs", "false", "false")]
    [InlineData("push", "server/Nx.Host/A.cs", "true", "false")]
    [InlineData("workflow_dispatch", "server/Nx.Host/A.cs", "true", "false")]
    [InlineData("schedule", "server/Nx.Host/A.cs", "true", "false")]
    public async Task AndroidIsCompiledOnce(string eventName, string path, string apk, string mobile)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync(eventName, path).ConfigureAwait(true);

        Assert.Equal(apk, flags["android_apk"]);
        Assert.Equal(mobile, flags["mobile"]);
        Assert.DoesNotContain("mobile_heads", flags.Keys);
    }

    /// <summary>
    /// A pull request runs the tests it can break: <c>client</c> and <c>server</c> are the two sides, <c>code</c> the
    /// tests that run for any code.
    /// </summary>
    [Theory]
    [InlineData("server/Nx.Host/A.cs", true, false, true)]
    [InlineData("ui/Nx.UI.Components/A.axaml", true, true, false)]
    [InlineData("wasm/Nx.Web/A.razor", true, false, false)]
    [InlineData("wasm/Nx.Web/wwwroot/css/a.css", true, false, false)]
    [InlineData("wasm/Nx.Web/wwwroot/_headers", true, false, true)]
    [InlineData("wasm/Nx.Web/wwwroot/appsettings.json", true, false, true)]
    [InlineData("wasm/Nx.Web/wwwroot/index.html", true, false, true)]
    [InlineData("wasm/Nx.Web/wwwroot/privacy/index.html", true, false, true)]
    [InlineData("wasm/Nx.Web/wwwroot/data-deletion/index.html", true, false, true)]
    [InlineData("wasm/Nx.Web/deploy/render-legal-pages.sh", true, false, true)]
    [InlineData("tests/wasm/Nx.Web.Tests/A.cs", true, false, false)]
    [InlineData("tests/architecture/Nx.Architecture.Tests/A.cs", true, false, false)]
    [InlineData("tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj", true, false, false)]
    [InlineData("contracts/Nx.Contracts.Common/A.cs", true, true, true)]
    [InlineData("server/Nx.Domain/A.cs", true, true, true)]
    [InlineData("socket/Nx.Socket/A.cs", true, true, true)]
    [InlineData("socket/Nx.Socket.Sessions/A.cs", true, true, false)]
    [InlineData("new-folder/a.txt", true, true, true)]
    [InlineData("tests/new-folder/A.cs", true, true, true)]
    [InlineData("tests/Nx.Tests.slnx", true, true, true)]
    [InlineData("ui/Nx.UI.Core/.editorconfig", true, true, true)]
    [InlineData("server/Directory.Build.props", true, true, true)]
    [InlineData(".github/workflows/ci.yml", true, true, true)]
    [InlineData("scripts/release.sh", true, false, true)]
    [InlineData("app/Nx.Android/A.cs", true, true, false)]
    [InlineData("brands/nx/android/a.png", true, true, false)]
    [InlineData("tests/socket/Nx.Socket.Tests/StalledServer.cs", true, true, false)]
    [InlineData("tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt", true, true, false)]
    [InlineData("deploy/postgres/runtime-role.sql", true, false, true)]
    [InlineData("deploy/docker/db-backup.Dockerfile", true, false, true)]
    [InlineData("deploy/backup/backup.sh", true, false, true)]
    [InlineData("tests/deploy/run.sh", true, false, true)]
    [InlineData("docs/assets/facebook.png", true, true, false)]
    [InlineData("docs/assets/zalo.png", true, true, false)]
    [InlineData("docs/assets/logo.png", true, true, false)]
    [InlineData("docs/assets/logo.ico", true, true, false)]
    [InlineData("docs/assets/logo-transparent.png", false, false, false)]
    [InlineData("docs/deploy/secrets-and-variables.md", true, false, false)]
    [InlineData("docs/a.md", false, false, false)]
    [InlineData(".github/workflows/deploy.yml", true, false, true)]
    [InlineData(".github/workflows/ios.yml", true, false, false)]
    [InlineData("scripts/ios.sh", true, false, true)]
    [InlineData("scripts/ios.test.sh", true, false, true)]
    public async Task APullRequestRunsTheTestsItCanBreak(string path, bool code, bool client, bool server)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path).ConfigureAwait(true);

        Assert.Equal(
            (path, code, client, server, "false"),
            (path, flags["code"] == "true", flags["client"] == "true", flags["server"] == "true", flags["windows_all"]));
    }

    /// <summary>
    /// The daily run and a run by hand run everything, the server tests on Windows among it. A push that nothing proves,
    /// here because GitHub does not answer, runs the same without that job.
    /// </summary>
    [Theory]
    [InlineData("schedule", "true")]
    [InlineData("workflow_dispatch", "true")]
    [InlineData("push", "false")]
    public async Task EveryOtherRunRunsEverything(string eventName, string windowsAll)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync(eventName, "docs/a.md").ConfigureAwait(true);

        Assert.All(
            ["code", "client", "server", "android", "smoke", "satellite_smoke", "android_apk", "installer", "windows_client"],
            name => Assert.Equal((name, "true"), (name, flags[name])));
        Assert.Equal(windowsAll, flags["windows_all"]);
        // The emulator job publishes the Android head, so no head is compiled on its own.
        Assert.Equal("false", flags["mobile"]);
    }

    /// <summary>A pull request runs a project's tests on Windows only for what Windows alone can break.</summary>
    [Theory]
    [InlineData("ui/Nx.UI.Storage/A.cs", true)]
    [InlineData("app/Nx.Shell/Services/Storage/A.cs", true)]
    [InlineData("app/Nx.Shell/ShellApplication.cs", true)]
    [InlineData("socket/Nx.Socket/A.cs", true)]
    [InlineData("installer/Nx.Install/A.cs", true)]
    [InlineData("tests/app/Nx.UI.Tests/Updates/A.cs", true)]
    [InlineData("Directory.Build.props", true)]
    [InlineData("ui/Nx.UI.Components/A.axaml", false)]
    [InlineData("installer/msi/Package.wxs", false)]
    [InlineData("server/Nx.Host/A.cs", false)]
    public async Task TheClientIsTestedOnWindowsForWhatWindowsCanBreak(string path, bool runs)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path).ConfigureAwait(true);

        Assert.Equal((path, runs), (path, flags["windows_client"] == "true"));
    }

    /// <summary>The shell tests of the satellites job run for what they read, and for nothing else.</summary>
    [Theory]
    [InlineData("deploy/remote-deploy.sh", ",remote-deploy,resolve-features,deploy,")]
    [InlineData(".github/workflows/deploy.yml", ",remote-deploy,")]
    [InlineData(".github/workflows/deploy-admin.yml", ",deploy,")]
    [InlineData("scripts/release.sh", ",release,")]
    [InlineData("scripts/ios.sh", ",ios,")]
    [InlineData("tests/deploy/run.sh", ",deploy,")]
    [InlineData("docs/deploy/secrets-and-variables.md", ",")]
    [InlineData("server/Nx.Host/A.cs", ",")]
    public async Task AShellTestRunsForWhatItReads(string path, string shell)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path).ConfigureAwait(true);

        Assert.Equal((path, shell), (path, flags["shell"]));
    }

    /// <summary>An error of the selection, here a project file it cannot read, runs everything.</summary>
    [Theory]
    [InlineData("server/Nx.Host/Nx.Host.csproj", "<Project><ItemGroup><ProjectReference Include=\"..\\Gone\\Gone.csproj\" /></ItemGroup></Project>")]
    [InlineData("server/Nx.Host/Nx.Host.csproj", "not a project file")]
    [InlineData("scripts/ci-select.py", "raise SystemExit(1)")]
    public async Task ABrokenSelectionRunsEverything(string path, string content)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync("pull_request", path, content).ConfigureAwait(true);

        Assert.Equal(("all", "true", "true", "true", ""), (flags["tests"], flags["client"], flags["server"], flags["windows_client"], flags["analyze"]));
    }

    /// <summary>
    /// A change in the folder of a test project selects it, and starts each job that runs it on a pull request, so that
    /// none is skipped. <c>test-in-parts.py</c> takes whole projects from the selection: none loses a class.
    /// </summary>
    [Fact]
    public async Task ASelectedProjectRunsInAJobThatItsChangeStarts()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string workflow = Read(".github/workflows/ci.yml");
        Dictionary<string, HashSet<string>> jobs = JobFlags(workflow);
        foreach (string project in Projects().Where(static p => Read(p).Contains("\"Microsoft.NET.Test.Sdk\"", StringComparison.Ordinal)))
        {
            Dictionary<string, string> flags = await DetectAsync("pull_request", $"{project[..project.LastIndexOf('/')]}/A.cs").ConfigureAwait(true);

            Assert.Contains(project, flags["tests"].Split(' '));
            Assert.All(jobs[project], flag => Assert.Equal((project, flag, "true"), (project, flag, flags[flag])));
        }

        Assert.All(
            JobStart().Split(workflow).Where(static job => job.Contains("test-in-parts.py", StringComparison.Ordinal) && JobCondition().Match(job).Groups["flag"].Value != "windows_all"),
            static job => Assert.Contains("\n      NX_SELECTED_TESTS: ${{ needs.changes.outputs.tests }}\n", job, StringComparison.Ordinal));
    }

    /// <summary>A selection that names nothing CI knows is an error, not a run without tests.</summary>
    [Theory]
    [InlineData("none", 0)]
    [InlineData("tests/b/B.csproj", 0)]
    [InlineData("", 1)]
    [InlineData("tests/gone/Gone.csproj", 1)]
    public async Task TheTestScriptTakesTheSelection(string selected, int code)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string folder = Directory.CreateTempSubdirectory("nx-selected-").FullName;
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(folder, "tests", "b"));
            await File.WriteAllTextAsync(Path.Combine(folder, "tests", "b", "B.csproj"), "<Project />").ConfigureAwait(true);
            ProcessStartInfo start = new("python3") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in new[] { "-I", Path.Combine(RepositoryLayout.Root, "scripts", "test-in-parts.py"), "tests/a/A.csproj" })
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment["NX_SELECTED_TESTS"] = selected;
            using Process python = Process.Start(start)!;
            Task<string> output = python.StandardOutput.ReadToEndAsync();
            _ = await python.StandardError.ReadToEndAsync().ConfigureAwait(true);
            await python.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(true);

            Assert.Equal((selected, code), (selected, python.ExitCode));
            Assert.Equal(code == 0, (await output.ConfigureAwait(true)).Contains("Not selected for this change: tests/a/A.csproj", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// The script reads project files on its own, so what it finds is what MSBuild evaluates for every project: the same
    /// references, each file taken from outside the project's folder, and no linked path that MSBuild takes nothing from.
    /// </summary>
    [Fact]
    public async Task TheGraphOfTheSelectionIsTheOneMsBuildEvaluates()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using JsonDocument graph = JsonDocument.Parse(await ScriptAsync([], "--graph").ConfigureAwait(true));
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        using SemaphoreSlim cores = new(Environment.ProcessorCount);
        Assert.Equal(Projects().Order(StringComparer.Ordinal), graph.RootElement.EnumerateObject().Select(static p => p.Name).Order(StringComparer.Ordinal));
        await Task.WhenAll(graph.RootElement.EnumerateObject().Select(async project =>
        {
            await cores.WaitAsync().ConfigureAwait(false);
            string answer;
            try
            {
                answer = await RunAsync(RepositoryLayout.Root, "\"$@\"", new Dictionary<string, string>(), dotnet, "msbuild", project.Name, "-nologo", "-getProperty:ApplicationIcon", "-getItem:ProjectReference," + string.Join(',', s_linkingItems)).ConfigureAwait(false);
            }
            finally
            {
                _ = cores.Release();
            }

            using JsonDocument evaluated = JsonDocument.Parse(answer);
            string folder = project.Name[..(project.Name.LastIndexOf('/') + 1)];
            ILookup<bool, string> items = evaluated.RootElement.GetProperty("Items").EnumerateObject()
                .SelectMany(static kind => kind.Value.EnumerateArray().Select(item => (Reference: kind.Name == "ProjectReference", Path: RepositoryLayout.Relative(item.GetProperty("FullPath").GetString()!))))
                .ToLookup(static item => item.Reference, static item => item.Path);
            // The one property that is a file of the build.
            string icon = evaluated.RootElement.GetProperty("Properties").GetProperty("ApplicationIcon").GetString()!.Replace('\\', '/');
            IEnumerable<string> properties = icon.Length == 0 ? [] : [RepositoryLayout.Relative(Path.GetFullPath(icon, Path.Combine(RepositoryLayout.Root, folder)))];
            string[] taken = [.. items[false].Concat(properties).Where(path => !path.StartsWith(folder, StringComparison.Ordinal) && !path.StartsWith("artifacts/", StringComparison.Ordinal) && !path.StartsWith("..", StringComparison.Ordinal))];
            string[] links = [.. project.Value.GetProperty("links").EnumerateArray().Select(static link => link.GetString()!)];
            static bool Covers(string link, string path) => link.EndsWith('/') ? path.StartsWith(link, StringComparison.Ordinal) : path == link;

            Assert.Equal(
                items[true].Order(StringComparer.Ordinal),
                project.Value.GetProperty("references").EnumerateArray().Select(static reference => reference.GetString()!));
            Assert.All(taken, path => Assert.True(links.Any(link => Covers(link, path)), $"{project.Name}: the script does not see {path}"));
            // An import is no item, nor is the folder of brands that comes with one.
            Assert.All(
                links.Where(static link => !link.EndsWith(".props", StringComparison.Ordinal) && !link.EndsWith(".targets", StringComparison.Ordinal) && !link.StartsWith("brands/", StringComparison.Ordinal)),
                link => Assert.True(taken.Any(path => Covers(link, path)), $"{project.Name}: MSBuild takes nothing from {link}"));
        })).ConfigureAwait(true);
    }

    /// <summary>
    /// Every file falls under a rule, a folder that is new runs everything, and no declared read names what is gone.
    /// </summary>
    [Fact]
    public async Task EveryFileHasARuleAndEveryDeclaredReadAFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string[] files = [.. CommittableFiles.All(), "new-folder/a.txt", "tests/new-folder/A.cs", "gone/Gone.csproj"];
        Dictionary<string, string> rules = (await ScriptAsync(files, "--explain", "--ignore", "^docs/|\\.md$").ConfigureAwait(true))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Split('\t'))
            .ToDictionary(static line => line[0], static line => line[1], StringComparer.Ordinal);

        Assert.Equal(files.Order(StringComparer.Ordinal), rules.Keys.Order(StringComparer.Ordinal));
        Assert.All(files[^3..], file => Assert.Equal((file, "everything"), (file, rules[file])));
        Assert.All(
            Projects().SelectMany(static project => DeclaredRead().Matches(Read(project))
                .Select(m => RepositoryLayout.Relative(Path.GetFullPath(Path.Combine(RepositoryLayout.Root, project, "..", m.Groups["path"].Value.Replace('\\', '/')))))),
            read => Assert.Contains(files, file => file == read || file.StartsWith(read.TrimEnd('/') + "/", StringComparison.Ordinal)));
    }

    /// <summary>A job output or a reader of it under another name is empty, and an empty flag skips its jobs.</summary>
    [Fact]
    public async Task EveryOutputOfTheDetectJobIsTheOneItsScriptWritesAndItsReadersName()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string workflow = Read(".github/workflows/ci.yml");
        Match[] declared = [.. Output().Matches(workflow).Cast<Match>()];
        string[] names = [.. declared.Select(static m => m.Groups["name"].Value)];
        Dictionary<string, string> written = await DetectAsync("pull_request", "ui/A.cs").ConfigureAwait(true);

        Assert.NotEmpty(names);
        Assert.All(declared, m => Assert.Equal(m.Groups["name"].Value, m.Groups["step"].Value));
        Assert.All(names, name => Assert.Contains(name, written.Keys));
        Assert.All(Reader().Matches(workflow), m => Assert.Contains(m.Groups["name"].Value, names));
    }

    [Fact]
    public void TheSmokeJobsPublishEveryNativeAotProject()
    {
        string workflow = Read(".github/workflows/ci.yml");
        string bake = Read(Bake);
        string script = Read("tests/deploy/satellite-smoke.sh");
        string[] satellites = Words(ScriptList().Match(script).Groups["names"].Value, ' ');
        string[] baked = Words(BakeList().Match(bake).Groups["names"].Value, ',');

        Assert.NotEmpty(satellites);
        Assert.Equal(satellites, baked);
        Assert.Contains($"\n          files: {Bake}\n          load: true\n", workflow, StringComparison.Ordinal);
        // With no argument the script starts every satellite of its list, from the images the bake file tags.
        Assert.Contains("\n          NX_SMOKE_SATELLITE_IMAGE: nx-{}:smoke\n        run: bash tests/deploy/satellite-smoke.sh\n", workflow, StringComparison.Ordinal);
        Assert.Contains("tags       = [\"nx-${service}:smoke\"]", bake, StringComparison.Ordinal);
        Assert.Contains("dockerfile = \"deploy/docker/${service}.Dockerfile\"", bake, StringComparison.Ordinal);
        Assert.Contains("\n          file: deploy/docker/host.Dockerfile\n", workflow, StringComparison.Ordinal);

        IEnumerable<string> published = satellites.Append("host")
            .SelectMany(static name => Publish().Matches(Read($"deploy/docker/{name}.Dockerfile")))
            .Select(static m => m.Groups["project"].Value);
        IEnumerable<string> native = s_publishedFolders
            .SelectMany(static top => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, top), "*.csproj", SearchOption.AllDirectories))
            .Where(static file => File.ReadAllText(file).Contains("<PublishAot>true</PublishAot>", StringComparison.Ordinal))
            .Select(RepositoryLayout.Relative);

        Assert.Equal(native.Order(StringComparer.Ordinal), published.Order(StringComparer.Ordinal));
    }

    private static string Read(string path)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, path)).ReplaceLineEndings("\n");

    private static List<string> Projects()
        => [.. CommittableFiles.All().Where(static file => file.EndsWith(".csproj", StringComparison.Ordinal))];

    private static async Task<string> ScriptAsync(string[] files, params string[] arguments)
    {
        string list = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(list, files).ConfigureAwait(false);
            return await RunAsync(
                RepositoryLayout.Root,
                "python3 -I scripts/ci-select.py \"${@:2}\" < \"$1\"",
                new Dictionary<string, string>(),
                [list, .. arguments]).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(list);
        }
    }

    private static string[] Words(string text, char separator)
        => [.. text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static w => w.Trim('"'))];

    /// <summary>The script of the step that classifies the changes.</summary>
    internal static string DetectScript()
    {
        string workflow = Read(".github/workflows/ci.yml");
        int start = workflow.IndexOf("        id: detect\n", StringComparison.Ordinal);
        Match body = Block().Match(workflow, start);

        Assert.True(start > 0 && body.Success, "The step that classifies the changes was not found.");
        return body.Value;
    }

    /// <summary>
    /// Puts into a folder what the step's script calls: the script files of the proof and of the selection, and a
    /// <c>gh</c> that stands before the real one on the <c>PATH</c>. Returns that <c>PATH</c>.
    /// </summary>
    internal static string Equip(string folder, string gh)
    {
        _ = Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        foreach (string script in new[] { "ci-proof.py", "ci-select.py" })
        {
            File.Copy(Path.Combine(RepositoryLayout.Root, "scripts", script), Path.Combine(folder, "scripts", script), overwrite: true);
        }

        return Stub(folder, gh);
    }

    private static string Stub(string folder, string gh)
    {
        string bin = Directory.CreateDirectory(Path.Combine(folder, "bin")).FullName;
        string stub = Path.Combine(bin, "gh");
        File.WriteAllText(stub, gh.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return $"{bin}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";
    }

    internal static async Task<string> RunAsync(string folder, string script, IReadOnlyDictionary<string, string> environment, params string[] arguments)
    {
        ProcessStartInfo start = new("bash") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("bash");
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string value) in environment)
        {
            start.Environment[name] = value;
        }

        using Process bash = Process.Start(start)!;
        Task<string> output = bash.StandardOutput.ReadToEndAsync();
        Task<string> error = bash.StandardError.ReadToEndAsync();
        await bash.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        string log = await output.ConfigureAwait(false) + await error.ConfigureAwait(false);
        Assert.True(bash.ExitCode == 0, log);
        return log;
    }

    /// <summary>The outputs the step wrote.</summary>
    internal static async Task<Dictionary<string, string>> FlagsAsync(string output)
        => (await File.ReadAllLinesAsync(output).ConfigureAwait(false))
            .Select(static line => line.Split('=', 2))
            .ToDictionary(static pair => pair[0], static pair => pair[1], StringComparer.Ordinal);

    /// <summary>
    /// Runs the workflow's own script in a repository that has the project files of this one and the selection script,
    /// and whose merge changes one file.
    /// </summary>
    private static async Task<Dictionary<string, string>> DetectAsync(string eventName, string path, string content = "")
    {
        string folder = Directory.CreateTempSubdirectory("nx-flags-").FullName;
        try
        {
            foreach (string file in CommittableFiles.All().Where(static file => Path.GetExtension(file) is ".csproj" or ".props" or ".targets").Append("scripts/ci-select.py"))
            {
                string copy = Path.Combine(folder, file);
                _ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(Path.Combine(RepositoryLayout.Root, file), copy);
            }

            const string git = "git -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false";
            // A file that is there already stays readable: it only gets one more line, unless the test gives its content.
            string setup = $"set -e\ngit init -q -b main .\ngit add -A\n{git} commit -q -m base\n{git} checkout -q -b work\n"
                + "mkdir -p \"$(dirname \"$1\")\"\nif [ -n \"$2\" ]; then printf '%s\\n' \"$2\" > \"$1\"; else echo >> \"$1\"; fi\ngit add -- \"$1\"\n"
                + $"{git} commit -q -m change\n{git} checkout -q main\n{git} merge -q --no-ff work -m merge\n";
            Dictionary<string, string> environment = new(StringComparer.Ordinal)
            {
                ["EVENT_NAME"] = eventName,
                ["GITHUB_OUTPUT"] = Path.Combine(folder, "output"),
                ["GITHUB_REPOSITORY"] = "o/r",
                ["NX_PROOF_WAIT_SECONDS"] = "0",
            };
            _ = await RunAsync(folder, setup, environment, path, content).ConfigureAwait(false);
            // GitHub answers nothing here, and no test may ask the real one.
            File.Copy(Path.Combine(RepositoryLayout.Root, "scripts", "ci-proof.py"), Path.Combine(folder, "scripts", "ci-proof.py"));
            environment["PATH"] = Stub(folder, "#!/bin/sh\nexit 1\n");

            _ = await RunAsync(folder, DetectScript(), environment).ConfigureAwait(false);

            return await FlagsAsync(Path.Combine(folder, "output")).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The flags of the jobs that run each test project, without the job that only the daily run has.</summary>
    private static Dictionary<string, HashSet<string>> JobFlags(string workflow)
    {
        Dictionary<string, HashSet<string>> flags = new(StringComparer.Ordinal);
        foreach (string job in JobStart().Split(workflow))
        {
            string flag = JobCondition().Match(job).Groups["flag"].Value;
            // The Windows jobs have rules of their own.
            if (flag is "" or "windows_all" or "windows_client")
            {
                continue;
            }

            foreach (Match project in TestProject().Matches(job))
            {
                if (!flags.TryGetValue(project.Value, out HashSet<string>? of))
                {
                    flags[project.Value] = of = new(StringComparer.Ordinal);
                }

                _ = of.Add(flag);
            }
        }

        Assert.NotEmpty(flags);
        return flags;
    }

    // The indented lines after `run: |`, blank ones among them.
    [GeneratedRegex(@"(?<=\n        run: \|\n)(?:(?: {10}.*| *)\n)+", RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    [GeneratedRegex(@"^      (?<name>\w+): \$\{\{ steps\.detect\.outputs\.(?<step>\w+) \}\}$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Output();

    [GeneratedRegex(@"needs\.changes\.outputs\.(?<name>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex Reader();

    [GeneratedRegex(@"^satellites=\((?<names>[^)]*)\)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ScriptList();

    [GeneratedRegex(@"service = \[(?<names>[^\]]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex BakeList();

    [GeneratedRegex(@"dotnet publish (?<project>\S+\.csproj)", RegexOptions.CultureInvariant)]
    private static partial Regex Publish();

    [GeneratedRegex(@"\n(?=  [a-z0-9-]+:\n)", RegexOptions.CultureInvariant)]
    private static partial Regex JobStart();

    [GeneratedRegex(@"\n    if: needs\.changes\.outputs\.(?<flag>\w+) == 'true'\n", RegexOptions.CultureInvariant)]
    private static partial Regex JobCondition();

    [GeneratedRegex(@"tests/\S+\.csproj", RegexOptions.CultureInvariant)]
    private static partial Regex TestProject();

    [GeneratedRegex(@"<ReadsAtRunTime Include=""(?<path>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex DeclaredRead();
}
