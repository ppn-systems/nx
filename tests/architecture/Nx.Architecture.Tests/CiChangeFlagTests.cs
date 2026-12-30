// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The jobs CI runs for a change, and what stands for the publishes it no longer runs on their own: the image builds
/// of the smoke tests publish every Native AOT project.
/// </summary>
public sealed partial class CiChangeFlagTests
{
    private const string Bake = "tests/deploy/satellite-smoke.hcl";
    private static readonly string[] s_publishedFolders = ["server", "satellites"];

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

    /// <summary>The head is compiled once: by the emulator job when it runs, else by the compile-only leg.</summary>
    [Theory]
    [InlineData("pull_request", "ui/Nx.UI.Components/A.axaml", "false", """[{"name":"android","os":"ubuntu-latest"}]""")]
    [InlineData("pull_request", "app/Nx.Android/A.cs", "true", "[]")]
    [InlineData("pull_request", "server/Nx.Host/A.cs", "false", "[]")]
    [InlineData("push", "server/Nx.Host/A.cs", "true", "[]")]
    [InlineData("workflow_dispatch", "server/Nx.Host/A.cs", "true", """[{"name":"ios","os":"macos-26"}]""")]
    public async Task AndroidIsCompiledOnce(string eventName, string path, string apk, string heads)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Dictionary<string, string> flags = await DetectAsync(eventName, path).ConfigureAwait(true);

        Assert.Equal(apk, flags["android_apk"]);
        Assert.Equal(heads, flags["mobile_heads"]);
        Assert.Equal(heads == "[]" ? "false" : "true", flags["mobile"]);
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

    private static string[] Words(string text, char separator)
        => [.. text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static w => w.Trim('"'))];

    /// <summary>Runs the workflow's own script in a repository whose merge changes one file.</summary>
    private static async Task<Dictionary<string, string>> DetectAsync(string eventName, string path)
    {
        string folder = Directory.CreateTempSubdirectory("nx-flags-").FullName;
        try
        {
            string workflow = Read(".github/workflows/ci.yml");
            int start = workflow.IndexOf("        id: detect\n", StringComparison.Ordinal);
            Match body = Block().Match(workflow, start);
            Assert.True(start > 0 && body.Success, "The step that classifies the changes was not found.");

            const string git = "git -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false";
            string setup = $"set -e\ngit init -q -b main .\n{git} commit -q --allow-empty -m base\n{git} checkout -q -b work\n"
                + "mkdir -p \"$(dirname \"$1\")\"\necho x > \"$1\"\ngit add -- \"$1\"\n"
                + $"{git} commit -q -m change\n{git} checkout -q main\n{git} merge -q --no-ff work -m merge\n";
            await RunAsync(folder, setup, path, eventName).ConfigureAwait(false);
            await RunAsync(folder, body.Value, path, eventName).ConfigureAwait(false);

            return (await File.ReadAllLinesAsync(Path.Combine(folder, "output")).ConfigureAwait(false))
                .Select(static line => line.Split('=', 2))
                .ToDictionary(static pair => pair[0], static pair => pair[1], StringComparer.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task RunAsync(string folder, string script, string path, string eventName)
    {
        ProcessStartInfo start = new("bash") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("bash");
        start.ArgumentList.Add(path);
        start.Environment["EVENT_NAME"] = eventName;
        start.Environment["GITHUB_OUTPUT"] = Path.Combine(folder, "output");

        using Process bash = Process.Start(start)!;
        Task<string> output = bash.StandardOutput.ReadToEndAsync();
        Task<string> error = bash.StandardError.ReadToEndAsync();
        await bash.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        Assert.True(bash.ExitCode == 0, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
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
}
