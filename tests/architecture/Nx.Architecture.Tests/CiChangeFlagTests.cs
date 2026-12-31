// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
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
    private static readonly string[] s_sides = ["client", "server"];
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
    [InlineData("tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj", true, true, true)]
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
    [InlineData("scripts/release.sh", true, true, true)]
    [InlineData("app/Nx.Android/A.cs", true, true, false)]
    [InlineData("brands/nx/android/a.png", true, true, false)]
    [InlineData("tests/socket/Nx.Socket.Tests/StalledServer.cs", true, true, false)]
    [InlineData("tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt", true, true, true)]
    [InlineData("deploy/postgres/runtime-role.sql", true, false, true)]
    [InlineData("deploy/docker/db-backup.Dockerfile", true, false, true)]
    [InlineData("deploy/backup/backup.sh", true, false, true)]
    [InlineData("tests/deploy/run.sh", true, false, true)]
    [InlineData("docs/assets/facebook.png", true, true, false)]
    [InlineData("docs/assets/zalo.png", true, true, false)]
    [InlineData("docs/assets/logo.png", true, true, false)]
    [InlineData("docs/assets/logo.ico", true, true, false)]
    [InlineData("docs/assets/logo-transparent.png", false, false, false)]
    [InlineData("docs/a.md", false, false, false)]
    [InlineData(".github/workflows/deploy.yml", false, false, false)]
    [InlineData(".github/workflows/ios.yml", true, false, false)]
    [InlineData("scripts/ios.sh", true, false, false)]
    [InlineData("scripts/ios.test.sh", true, false, false)]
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
            ["code", "client", "server", "android", "smoke", "satellite_smoke", "android_apk", "installer"],
            name => Assert.Equal((name, "true"), (name, flags[name])));
        Assert.Equal(windowsAll, flags["windows_all"]);
        // The emulator job publishes the Android head, so no head is compiled on its own.
        Assert.Equal("false", flags["mobile"]);
    }

    /// <summary>
    /// Skipping a test that a change can break looks like success. So every folder a test project reaches, through its
    /// references and the files it links, sets the flags of the jobs that run the project, and a folder of production
    /// code runs no side's tests that do not reach it.
    /// </summary>
    [Fact]
    public async Task EveryFolderATestProjectReachesRunsItsJobs()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, HashSet<string>> jobs = JobFlags(RepositoryLayout.ReadText(".github/workflows/ci.yml"));
        Assert.All(
            Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "tests"), "*.csproj", SearchOption.AllDirectories)
                .Where(static path => File.ReadAllText(path).Contains("\"Microsoft.NET.Test.Sdk\"", StringComparison.Ordinal))
                .Select(RepositoryLayout.Relative),
            project => Assert.Contains(project, jobs.Keys));

        Assert.Empty(await UncoveredAsync(RepositoryLayout.Root, jobs).ConfigureAwait(true));
    }

    [Fact]
    public async Task AReferenceNoRuleCoversIsReported()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = Directory.CreateTempSubdirectory("nx-closure-").FullName;
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, "tests", "x"));
            _ = Directory.CreateDirectory(Path.Combine(root, "wasm", "W"));
            await File.WriteAllTextAsync(Path.Combine(root, "wasm", "W", "W.csproj"), "<Project />").ConfigureAwait(true);
            await File.WriteAllTextAsync(
                Path.Combine(root, "tests", "x", "X.csproj"),
                """
                <Project>
                  <ItemGroup>
                    <ProjectReference Include="..\..\wasm\W\W.csproj" />
                    <ProjectReference Include="..\..\gone\G.csproj" />
                    <Content Include="..\..\docs\guide.png" />
                    <None Include="$(Elsewhere)\a.txt" />
                  </ItemGroup>
                </Project>
                """).ConfigureAwait(true);

            List<string> problems = await UncoveredAsync(
                root,
                new(StringComparer.Ordinal) { ["tests/x/X.csproj"] = ["client"] }).ConfigureAwait(true);

            Assert.Equal(
                [
                    "docs/guide.png: client is not set, although tests/x/X.csproj reaches it",
                    "tests/x/X.csproj: cannot resolve $(Elsewhere)\\a.txt",
                    "tests/x/X.csproj: cannot resolve ..\\..\\gone\\G.csproj",
                    "wasm/W/A.cs: client is not set, although tests/x/X.csproj reaches it",
                ],
                problems);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A job output or a reader of it under another name is empty, and an empty flag skips its jobs.</summary>
    [Fact]
    public async Task EveryOutputOfTheDetectJobIsTheOneItsScriptWritesAndItsReadersName()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string workflow = RepositoryLayout.ReadText(".github/workflows/ci.yml");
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
        string workflow = RepositoryLayout.ReadText(".github/workflows/ci.yml");
        string bake = RepositoryLayout.ReadText(Bake);
        string script = RepositoryLayout.ReadText("tests/deploy/satellite-smoke.sh");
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
            .SelectMany(static name => Publish().Matches(RepositoryLayout.ReadText($"deploy/docker/{name}.Dockerfile")))
            .Select(static m => m.Groups["project"].Value);
        IEnumerable<string> native = s_publishedFolders
            .SelectMany(static top => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, top), "*.csproj", SearchOption.AllDirectories))
            .Where(static file => File.ReadAllText(file).Contains("<PublishAot>true</PublishAot>", StringComparison.Ordinal))
            .Select(RepositoryLayout.Relative);

        Assert.Equal(native.Order(StringComparer.Ordinal), published.Order(StringComparer.Ordinal));
    }

    private static string[] Words(string text, char separator)
        => [.. text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static w => w.Trim('"'))];

    /// <summary>The script of the step that classifies the changes.</summary>
    internal static string DetectScript()
    {
        string workflow = RepositoryLayout.ReadText(".github/workflows/ci.yml");
        int start = workflow.IndexOf("        id: detect\n", StringComparison.Ordinal);
        Match body = Block().Match(workflow, start);

        Assert.True(start > 0 && body.Success, "The step that classifies the changes was not found.");
        return body.Value;
    }

    /// <summary>
    /// Puts into a folder what the step's script calls: the script file of the proof, and a <c>gh</c> that stands before
    /// the real one on the <c>PATH</c>. Returns that <c>PATH</c>.
    /// </summary>
    internal static string Equip(string folder, string gh)
    {
        _ = Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        File.Copy(Path.Combine(RepositoryLayout.Root, "scripts", "ci-proof.py"), Path.Combine(folder, "scripts", "ci-proof.py"), overwrite: true);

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

    /// <summary>Runs the workflow's own script in a repository whose merge changes one file.</summary>
    private static async Task<Dictionary<string, string>> DetectAsync(string eventName, string path)
    {
        string folder = Directory.CreateTempSubdirectory("nx-flags-").FullName;
        try
        {
            const string git = "git -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false";
            string setup = $"set -e\ngit init -q -b main .\n{git} commit -q --allow-empty -m base\n{git} checkout -q -b work\n"
                + "mkdir -p \"$(dirname \"$1\")\"\necho x > \"$1\"\ngit add -- \"$1\"\n"
                + $"{git} commit -q -m change\n{git} checkout -q main\n{git} merge -q --no-ff work -m merge\n";
            Dictionary<string, string> environment = new(StringComparer.Ordinal)
            {
                ["EVENT_NAME"] = eventName,
                ["GITHUB_OUTPUT"] = Path.Combine(folder, "output"),
                ["GITHUB_REPOSITORY"] = "o/r",
                ["NX_PROOF_WAIT_SECONDS"] = "0",
            };
            _ = await RunAsync(folder, setup, environment, path).ConfigureAwait(false);
            // GitHub answers nothing here, and no test may ask the real one.
            environment["PATH"] = Equip(folder, "#!/bin/sh\nexit 1\n");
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
            if (flag is "" or "windows_all")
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

    /// <summary>What the rules of the script miss, or run for nothing, in the folders the test projects reach.</summary>
    private static async Task<List<string>> UncoveredAsync(string root, Dictionary<string, HashSet<string>> jobs)
    {
        SortedSet<string> problems = new(StringComparer.Ordinal);
        Dictionary<string, List<string>> reached = new(StringComparer.Ordinal);
        foreach (string project in jobs.Keys)
        {
            foreach (string path in Reach(root, project, problems))
            {
                if (!reached.TryGetValue(path, out List<string>? by))
                {
                    reached[path] = by = [];
                }

                by.Add(project);
            }
        }

        using SemaphoreSlim cores = new(Environment.ProcessorCount);
        await Task.WhenAll(reached.Select(async entry =>
        {
            await cores.WaitAsync().ConfigureAwait(false);
            Dictionary<string, string> set;
            try
            {
                set = await DetectAsync("pull_request", entry.Key).ConfigureAwait(false);
            }
            finally
            {
                _ = cores.Release();
            }

            lock (problems)
            {
                foreach (string project in entry.Value)
                {
                    foreach (string flag in jobs[project].Where(flag => set[flag] != "true"))
                    {
                        _ = problems.Add($"{entry.Key}: {flag} is not set, although {project} reaches it");
                    }
                }

                // For the folders of production code: a test project reads files of another's folder, and a linked or
                // imported file may run more by its own name, as any .props does.
                if (entry.Key.EndsWith("/A.cs", StringComparison.Ordinal) && !entry.Key.StartsWith("tests/", StringComparison.Ordinal))
                {
                    foreach (string flag in s_sides.Where(flag => set[flag] == "true" && !entry.Value.Any(p => jobs[p].Contains(flag))))
                    {
                        _ = problems.Add($"{entry.Key}: {flag} is set, although no test of that side reaches it");
                    }
                }
            }
        })).ConfigureAwait(false);

        return [.. problems];
    }

    /// <summary>
    /// A file for each folder of a project and of the projects it references, and the files that they link and import.
    /// </summary>
    private static HashSet<string> Reach(string root, string project, SortedSet<string> problems)
    {
        ILookup<string, string> brand = BrandValues(root);
        HashSet<string> reached = new(StringComparer.Ordinal);
        HashSet<string> read = new(StringComparer.Ordinal);
        Queue<(string File, string Project)> files = new([(project, project)]);

        while (files.TryDequeue(out (string File, string Project) at))
        {
            if (!read.Add(at.File))
            {
                continue;
            }

            if (at.File == at.Project)
            {
                _ = reached.Add($"{Folder(at.File)}/A.cs");
            }

            foreach (XElement element in XDocument.Load(Path.Combine(root, at.File)).Descendants())
            {
                bool reference = element.Name.LocalName == "ProjectReference";
                bool import = element.Name.LocalName == "Import";
                string? value = element.Attribute(import ? "Project" : "Include")?.Value;
                if (value is null || !(reference || import || s_linkingItems.Contains(element.Name.LocalName)))
                {
                    continue;
                }

                // Written into the build's own output, and the search for the Directory.Build.props above.
                if (value == "$(_ClientBrandGeneratedFile)" || value.StartsWith("$([MSBuild]::GetPathOfFileAbove(", StringComparison.Ordinal))
                {
                    continue;
                }

                // An item's path starts at the project's folder, an import's at the folder of the file that imports.
                foreach (string? path in Resolve(root, Folder(import ? at.File : at.Project), Folder(at.File), value, brand))
                {
                    if (path is null || (reference && !File.Exists(Path.Combine(root, path))))
                    {
                        _ = problems.Add($"{at.Project}: cannot resolve {value}");
                    }
                    else if (reference)
                    {
                        files.Enqueue((path, path));
                    }
                    else
                    {
                        _ = reached.Add(path);
                        if (import && File.Exists(Path.Combine(root, path)))
                        {
                            files.Enqueue((path, at.Project));
                        }
                    }
                }
            }
        }

        return reached;
    }

    /// <summary>
    /// A path of an MSBuild file from the root; null for one that cannot be read. <c>$(Brand…)</c> stands for
    /// <c>brands/</c> and for the values <c>Brand.props</c> gives it for <c>nx</c>.
    /// </summary>
    private static IEnumerable<string?> Resolve(string root, string from, string thisFolder, string value, ILookup<string, string> brand)
    {
        value = value.Replace("$(MSBuildThisFileDirectory)", Path.Combine(root, thisFolder) + "/", StringComparison.Ordinal)
            .Replace("$(BrandSlug)", "nx", StringComparison.Ordinal);
        Match property = BrandProperty().Match(value);
        if (property.Success)
        {
            yield return "brands/A.cs";
            foreach (string of in brand[property.Groups["name"].Value])
            {
                string one = value.Replace(property.Value, of, StringComparison.Ordinal);
                foreach (string? path in Resolve(root, from, "brands", one, brand))
                {
                    yield return path;
                }
            }

            yield break;
        }

        if (value.Contains("$(", StringComparison.Ordinal))
        {
            yield return null;
            yield break;
        }

        string full = Path.GetFullPath(Path.Combine(root, from, value.Replace('\\', '/').Replace("*", "x", StringComparison.Ordinal)));
        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        yield return relative.StartsWith("..", StringComparison.Ordinal) ? null : relative;
    }

    private static ILookup<string, string> BrandValues(string root)
    {
        string props = Path.Combine(root, "brands", "Brand.props");
        return (File.Exists(props) ? XDocument.Load(props).Descendants("PropertyGroup") : [])
            .Where(static group => group.Attribute("Condition")?.Value.Contains("!= 'nx'", StringComparison.Ordinal) != true)
            .SelectMany(static group => group.Elements())
            .Where(static element => element.Name.LocalName.StartsWith("Brand", StringComparison.Ordinal) && !element.Value.Contains("$(Brand", StringComparison.Ordinal))
            .ToLookup(static element => element.Name.LocalName, static element => element.Value, StringComparer.Ordinal);
    }

    private static string Folder(string path)
        => path[..Math.Max(path.LastIndexOf('/'), 0)];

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

    [GeneratedRegex(@"\$\((?<name>Brand\w+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex BrandProperty();
}
