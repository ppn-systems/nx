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
/// One CI run analyzes the code once: a test shard builds <c>tests/Nx.Tests.slnx</c> with analyzers and the other builds
/// only compile. That build is then the only check of code style, trimming and of reflection that nothing calls, so it
/// has to hold every project and every C# file, and nothing may turn its analyzers off. The mobile heads are not in it:
/// each is analyzed only where it is built, which for the iOS head is the workflow ios.yml, run by hand or weekly.
/// </summary>
public sealed partial class CiAnalyzerRunTests
{
    private const string Solution = "tests/Nx.Tests.slnx";
    private const string SwitchedByTheMatrix = "      RunAnalyzers: ${{ matrix.analyzers }}\n";
    private const string AffectedOnly = "'$(NX_ANALYZE)' != '' and !$(NX_ANALYZE.Contains(';$(MSBuildProjectName);'))";

    private static readonly string[] s_mobileHeads = ["app/Nx.Android/Nx.Android.csproj", "app/Nx.iOS/Nx.iOS.csproj"];

    private static readonly string[] s_switches =
        ["RunAnalyzers", "RunAnalyzersDuringBuild", "EnableNETAnalyzers", "EnableTrimAnalyzer", "EnableAotAnalyzer"];

    [Fact]
    public void TheSolutionTheAnalyzersRunOnHoldsEveryProjectButTheMobileHeads()
    {
        XDocument solution = XDocument.Load(Path.Combine(RepositoryLayout.Root, Solution));
        string[] listed = [.. solution.Descendants("Project")
            .Select(static project => Path.GetRelativePath(
                RepositoryLayout.Root,
                Path.GetFullPath(Path.Combine(RepositoryLayout.Root, "tests", project.Attribute("Path")!.Value.Replace('\\', '/')))).Replace('\\', '/'))];

        Assert.Empty(Projects().Except(s_mobileHeads, StringComparer.Ordinal).Except(listed, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryCSharpFileIsInAProjectOrBuiltByNameWithTheSolution()
    {
        string[] folders = [.. Projects().Select(static project => project[..(project.LastIndexOf('/') + 1)])];
        IReadOnlyList<string> byName = TargetsBuiltWith(Entry(AnalyzingShard()));

        List<string> unanalyzed = [.. CommittableFiles.All()
            .Where(static file => file.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => !folders.Any(folder => file.StartsWith(folder, StringComparison.Ordinal)))
            .Where(file => !byName.Contains(file, StringComparer.Ordinal))];

        Assert.Empty(unanalyzed);
    }

    [Fact]
    public void TheShardThatBuildsTheSolutionKeepsItsAnalyzers()
    {
        string workflow = Workflow();
        string job = Job(workflow, "test");

        Assert.DoesNotContain("analyzers:", Entry(AnalyzingShard()), StringComparison.Ordinal);
        Assert.Empty(SwitchesIn(workflow[..workflow.IndexOf("\njobs:\n", StringComparison.Ordinal)]));
        // The one mention the job may have takes its value from the matrix entry, which has none for this shard.
        Assert.Empty(SwitchesIn(job.Replace(SwitchedByTheMatrix, string.Empty, StringComparison.Ordinal)));
        string actions = Path.Combine(RepositoryLayout.Root, ".github", "actions");
        Assert.All(Directory.EnumerateFiles(actions, "*", SearchOption.AllDirectories), static file => Assert.Empty(SwitchesIn(File.ReadAllText(file))));

        // The command is this and nothing more.
        Assert.Contains(
            """
                    env:
                      PROJECTS: ${{ matrix.build || matrix.projects }}
                      # A pull request analyzes what it can break (Directory.Build.props); empty analyzes every project.
                      NX_ANALYZE: ${{ needs.changes.outputs.analyze }}
                    run: |
                      set -euo pipefail
                      for p in $PROJECTS; do
                        dotnet build "$p" -c Release
                      done

            """.ReplaceLineEndings("\n"),
            job,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheStepsThatBuildAMobileHeadKeepTheirAnalyzers()
    {
        string[] workflows = [Workflow(), Workflow("ios.yml")];
        List<(string Job, string Step)> heads =
        [
            .. workflows.SelectMany(static workflow => JobKey().Matches(workflow[workflow.IndexOf("\njobs:\n", StringComparison.Ordinal)..])
                .Select(match => Job(workflow, match.Groups["key"].Value))
                .SelectMany(static job => job.Split("\n      - ").Skip(1).Select(step => (job, step)))
                .Where(static at => HeadBuild().IsMatch(at.step))),
        ];

        // Android alone, iOS, and the APK the emulator job publishes; another step would be checked with them.
        Assert.All(
            ["dotnet build app/Nx.Android/", "dotnet build app/Nx.iOS/", "dotnet publish app/Nx.Android/"],
            command => Assert.Contains(heads, at => at.Step.Contains(command, StringComparison.Ordinal)));
        Assert.All(workflows, static workflow => Assert.Empty(SwitchesIn(workflow[..workflow.IndexOf("\njobs:\n", StringComparison.Ordinal)])));
        Assert.All(heads, static at =>
        {
            Assert.Empty(SwitchesIn(at.Step));
            // What comes before the steps is the job's own, its environment included.
            Assert.Empty(SwitchesIn(at.Job[..at.Job.IndexOf("\n    steps:\n", StringComparison.Ordinal)]));
        });
    }

    [Fact]
    public void TheOtherWorkflowsKeepTheirAnalyzers()
    {
        string[] workflows = [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github", "workflows"), "*.yml")
            .Where(static file => Path.GetFileName(file) != "ci.yml")];

        Assert.NotEmpty(workflows);
        Assert.All(workflows, static file => Assert.Empty(SwitchesIn(File.ReadAllText(file))));
    }

    [Fact]
    public void NoProjectOrSharedBuildFileTurnsAnalyzersOff()
    {
        // A project may say that an analyzer is on. Any other value, an expression included, may turn it off.
        List<string> off = [.. CommittableFiles.All()
            .Where(static file => Path.GetExtension(file) is ".csproj" or ".props" or ".targets")
            .SelectMany(static file => XDocument.Load(Path.Combine(RepositoryLayout.Root, file)).Descendants()
                .Where(element => s_switches.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                    && !(file == "Directory.Build.props" && (string?)element.Parent!.Attribute("Condition") == AffectedOnly)
                    && !string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                .Select(element => $"{file}: {element.Name.LocalName} is '{element.Value.Trim()}'"))];
        Assert.Empty(off);
        // The one condition that does turn them off, for a project a pull request cannot break, stands there once.
        Assert.Equal(["Directory.Build.props"], CommittableFiles.All().Where(static file => Path.GetExtension(file) is ".csproj" or ".props" or ".targets"
            && File.ReadAllText(Path.Combine(RepositoryLayout.Root, file)).Contains("Condition=\"'$(NX_ANALYZE)'", StringComparison.Ordinal)));
        Assert.Equal(["ci.yml"], Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github", "workflows"))
            .Where(static file => File.ReadAllText(file).Contains("NX_ANALYZE:", StringComparison.Ordinal))
            .Select(static file => Path.GetFileName(file)));

        // A response file passes properties to every build under its folder.
        List<string> responses = [.. CommittableFiles.All()
            .Where(static file => file.EndsWith(".rsp", StringComparison.OrdinalIgnoreCase))
            .Where(static file => SwitchesIn(File.ReadAllText(Path.Combine(RepositoryLayout.Root, file))).Count > 0)];
        Assert.Empty(responses);
    }

    private static List<string> Projects()
    {
        List<string> projects = [.. CommittableFiles.All().Where(static file => file.EndsWith(".csproj", StringComparison.Ordinal))];
        Assert.NotEmpty(projects);
        return projects;
    }

    private static List<string> SwitchesIn(string text)
        => [.. s_switches.Where(name => text.Contains(name, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The one matrix entry of the test shards that builds the solution.</summary>
    private static string AnalyzingShard()
    {
        string[] entries = Job(Workflow(), "test").Split("\n          - shard: ")[1..];
        entries[^1] = entries[^1][..entries[^1].IndexOf("\n    steps:\n", StringComparison.Ordinal)];
        return Assert.Single(entries, static entry => TargetsBuiltWith(Entry(entry)).Contains(Solution, StringComparer.Ordinal));
    }

    // A comment that introduces the next entry is not a part of this one.
    private static string Entry(string entry)
        => string.Join('\n', entry.Split('\n').Where(static line => !line.TrimStart().StartsWith('#'))) + "\n";

    private static IReadOnlyList<string> TargetsBuiltWith(string entry)
        => BuildList().Match(entry).Groups["targets"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Workflow(string name = "ci.yml")
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", name)).ReplaceLineEndings("\n");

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

    [GeneratedRegex(@"^ +build: (?<targets>.+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex BuildList();

    [GeneratedRegex(@"^  (?<key>[a-z0-9-]+):$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobKey();

    [GeneratedRegex(@"dotnet (?:build|publish) app/Nx\.(?:Android|iOS)/", RegexOptions.CultureInvariant)]
    private static partial Regex HeadBuild();
}
