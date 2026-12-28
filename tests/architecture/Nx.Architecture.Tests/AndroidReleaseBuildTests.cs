// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The released APK is trimmed and compiled ahead of time, and it is released only after an APK published the same way
/// has started in an emulator. Neither shows in a build or a test: an interpreted app works, only slowly, and a trimmed
/// app that cannot start fails first on a phone.
/// </summary>
public sealed partial class AndroidReleaseBuildTests
{
    private const string CheckScript = "scripts/android-emulator-check.sh";

    [GeneratedRegex(@"(PublishTrimmed|RunAOTCompilation|AndroidEnableProfiledAot|TrimMode|TrimmerSingleWarn|ILLinkTreatWarningsAsErrors|_ExtraTrimmerArgs|PublishAot)\s*[=:]")]
    private static partial Regex BuildSwitch();

    [Fact]
    public void AReleaseBuildOfTheAndroidHeadIsTrimmedAndCompiledInFull()
    {
        XDocument project = XDocument.Load(Path.Combine(RepositoryLayout.Root, "app", "Nx.Android", "Nx.Android.csproj"));

        // Each is set once, in the Release group: nothing elsewhere in the file takes it back.
        foreach (string name in (string[])["PublishTrimmed", "RunAOTCompilation", "AndroidEnableProfiledAot", "TrimMode"])
        {
            _ = Assert.Single(project.Descendants(name));
        }

        Dictionary<string, string> release = project.Root!
            .Elements("PropertyGroup")
            .Where(group => (string?)group.Attribute("Condition") == "'$(Configuration)' == 'Release'")
            .Elements()
            .ToDictionary(property => property.Name.LocalName, property => property.Value);

        Assert.Equal("true", release.GetValueOrDefault("PublishTrimmed"));
        Assert.Equal("true", release.GetValueOrDefault("RunAOTCompilation"));
        Assert.Equal("false", release.GetValueOrDefault("AndroidEnableProfiledAot"));
        Assert.Equal("partial", release.GetValueOrDefault("TrimMode"));
    }

    [Fact]
    public void TheReleaseWorkflowPassesNoSwitchOfItsOwn()
        => Assert.Empty(Switches(Workflow("packages.yml")));

    [Fact]
    public void TheSwitchScanFindsASwitch()
        => Assert.Equal(
            ["-p:PublishTrimmed=false", "RunAOTCompilation: false"],
            Switches("run: |\n  # PublishTrimmed=false in a comment\n  dotnet publish -p:PublishTrimmed=false\n  RunAOTCompilation: false\n"));

    [Fact]
    public void TheApkIsSignedOnlyAfterItStartedInAnEmulator()
    {
        string packages = Workflow("packages.yml");
        string check = Job(packages, "android-check");

        string android = Job(packages, "android");

        Assert.Contains("\n    needs: [plan, android-check]\n", android, StringComparison.Ordinal);
        // No status function (always, cancelled, failure): with one the job would sign after a failed check.
        Assert.Contains("\n    if: needs.plan.outputs.android == 'true'\n", android, StringComparison.Ordinal);
        AssertRunsTheCheckAndKeepsItsResult(check, "${NX_CHECK_PACKAGE}");
        Assert.DoesNotContain(": write", check, StringComparison.Ordinal);
        Assert.Contains("permissions:\n      contents: read\n", check, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", check, StringComparison.Ordinal);
        Assert.DoesNotContain("environment:", check, StringComparison.Ordinal);
        Assert.DoesNotContain("continue-on-error", check, StringComparison.Ordinal);
    }

    /// <summary>A brand build has its own name, package and pre-filled server: checking another one says nothing about it.</summary>
    [Theory]
    [InlineData("android-check")]
    [InlineData("android")]
    public void TheCheckedApkAndTheSignedOneAreTheSameBrand(string key)
    {
        string job = Job(Workflow("packages.yml"), key);

        Assert.Contains("\n        brand: ${{ fromJson(needs.plan.outputs.brands_matrix) }}\n", job, StringComparison.Ordinal);
        Assert.Contains("BRAND: ${{ matrix.brand }}\n", job, StringComparison.Ordinal);
        Assert.Contains("brand_args+=(\"-p:Brand=$BRAND\")", job, StringComparison.Ordinal);
        Assert.Contains("\"${brand_args[@]}\"", job, StringComparison.Ordinal);
    }

    [Fact]
    public void CiRunsTheSameCheckAndTheGateWaitsForIt()
    {
        string ci = Workflow("ci.yml");
        string job = Job(ci, "android-emulator");
        string gate = Job(ci, "gate");

        AssertRunsTheCheckAndKeepsItsResult(job, "com.ppnsys.nx");
        Assert.DoesNotContain("continue-on-error", job, StringComparison.Ordinal);
        Assert.Empty(Switches(job));
        Assert.Contains("android-emulator]", gate, StringComparison.Ordinal);
        Assert.Contains("check \"Android APK starts\" \"$ANDROID_APK\" \"$R_EMULATOR\"", gate, StringComparison.Ordinal);
    }

    /// <summary>The changes that can break the publish or the start of the app are the ones that run the check.</summary>
    [Theory]
    [InlineData("app/Nx.Android/Nx.Android.csproj", true)]
    [InlineData("app/Nx.Android/Linker/TrimSuppressions.xml", true)]
    [InlineData("brands/Brand.targets", true)]
    [InlineData("scripts/android-emulator-check.sh", true)]
    [InlineData(".github/workflows/ci.yml", true)]
    [InlineData(".github/workflows/packages.yml", true)]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("Directory.Build.props", true)]
    [InlineData("Directory.Build.targets", true)]
    [InlineData(".github/actions/setup-dotnet/action.yml", true)]
    [InlineData("ui/Nx.UI.Components/Views/AppShellView.axaml", false)]
    [InlineData("docs/deploy/packages.md", false)]
    public void CiChoosesTheChangesThatRunTheCheck(string path, bool runs)
    {
        Match pattern = Regex.Match(Workflow("ci.yml"), "apk_re='(?<pattern>[^']+)'", RegexOptions.None, TimeSpan.FromSeconds(1));

        Assert.True(pattern.Success, "ci.yml no longer says which changes run the emulator check (apk_re).");
        Assert.Equal(runs, Regex.IsMatch(path, pattern.Groups["pattern"].Value, RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// A change to a workflow that the check guards must run the tests: CI skips them for the files its <c>ignore</c>
    /// pattern names.
    /// </summary>
    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".github/workflows/packages.yml")]
    [InlineData("scripts/android-emulator-check.sh")]
    public void CiRunsTheTestsForAChangeTheGuardsRead(string path)
    {
        Match pattern = Regex.Match(Workflow("ci.yml"), "ignore='(?<pattern>[^']+)'", RegexOptions.None, TimeSpan.FromSeconds(1));

        Assert.True(pattern.Success, "ci.yml no longer says which changes run no test (ignore).");
        Assert.DoesNotMatch(pattern.Groups["pattern"].Value, path);
    }

    /// <summary>The script's line ends with the APK: nothing after it can swallow its result.</summary>
    private static void AssertRunsTheCheckAndKeepsItsResult(string job, string package)
        => Assert.Contains(
            $"        run: bash {CheckScript} \"$RUNNER_TEMP/apk/{package}-Signed.apk\"\n",
            job,
            StringComparison.Ordinal);

    private static string Workflow(string name)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", name)).ReplaceLineEndings("\n");

    /// <summary>The text of one job: from its key to the next key at the same depth.</summary>
    private static string Job(string workflow, string key)
    {
        Match job = Regex.Match(
            workflow,
            $@"^  {Regex.Escape(key)}:\n(?:(?:    .*|  #.*| *)\n)*",
            RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        Assert.True(job.Success, $"No job '{key}' in the workflow.");
        return job.Value;
    }

    /// <summary>Every build switch a workflow sets outside its comments, with the line's words around it.</summary>
    private static List<string> Switches(string workflow)
        => [.. workflow.Split('\n')
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith('#') && BuildSwitch().IsMatch(line))
            .Select(line => line.Replace("dotnet publish ", string.Empty, StringComparison.Ordinal))];
}
