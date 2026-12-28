// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// CI splits the tests over Linux shards and Windows jobs to answer a pull request sooner. Each test project is run
/// once on each system, and <c>CI gate</c> answers for every job.
/// </summary>
public sealed partial class CiTestShardTests
{
    private const string FilterArguments = "$filterArgs = @('--filter', 'Category!=Integration')";

    [Fact]
    public void EveryTestProjectIsInExactlyOneLinuxShard()
    {
        string workflow = Workflow();
        List<Shard> shards = Shards(workflow);

        // An entry the pattern does not read would leave its shard and its expected count unchecked.
        Assert.Equal(ShardStart().Count(Job(workflow, "test")), shards.Count);
        Assert.Empty(Misplaced(TestProjects(), shards.SelectMany(static s => s.Projects)));
        // A shard fails on any other number of passed projects.
        Assert.All(shards, static s => Assert.Equal((s.Name, s.Projects.Count), (s.Name, s.Expected)));
    }

    [Fact]
    public void EveryTestProjectIsInExactlyOneWindowsJob()
    {
        IEnumerable<string> run = WindowsJobs(Workflow()).SelectMany(static job => TestLines(job.Text)).Select(static line => line.Project);

        Assert.Empty(Misplaced(TestProjects(), run));
    }

    [Fact]
    public void WindowsFiltersOutTheIntegrationTestsAndNothingElse()
    {
        string workflow = Workflow();
        SortedSet<string> filtered = new(
            WindowsJobs(workflow).SelectMany(static job => TestLines(job.Text))
                .Where(static line => line.Arguments.Contains("@filterArgs", StringComparison.Ordinal))
                .Select(static line => line.Project),
            StringComparer.Ordinal);
        SortedSet<string> withIntegrationTests = new(TestProjects().Where(HasIntegrationTests), StringComparer.Ordinal);

        Assert.Equal(withIntegrationTests, filtered);
        Assert.All(
            workflow.Split('\n').Select(static line => line.Trim()).Where(static line => line.Contains("--filter", StringComparison.Ordinal)),
            static line => Assert.Equal(FilterArguments, line));
    }

    [Fact]
    public void EveryTestStepRunsAndReportsItsFailure()
    {
        string workflow = Workflow();

        Assert.DoesNotContain("continue-on-error", workflow, StringComparison.Ordinal);
        foreach ((string name, string text) in WindowsJobs(workflow))
        {
            foreach (string step in Steps(text).Where(static s => s.Contains("dotnet ", StringComparison.Ordinal)))
            {
                Assert.DoesNotContain("\n        if:", step, StringComparison.Ordinal);
                // Without both, pwsh goes on after a failed command and the step takes the last one's result.
                int first = step.IndexOf("          dotnet ", StringComparison.Ordinal);
                int native = step.IndexOf("$PSNativeCommandUseErrorActionPreference = $true\n", StringComparison.Ordinal);
                int stop = step.IndexOf("$ErrorActionPreference = 'Stop'\n", StringComparison.Ordinal);
                Assert.True(native >= 0 && native < first && stop >= 0 && stop < first, $"Job '{name}' must stop at the first failed dotnet command.");
            }
        }

        string[] loops = [.. Steps(Job(workflow, "test")).Where(static s => s.Contains("for p in $PROJECTS; do\n", StringComparison.Ordinal))];
        Assert.Equal(2, loops.Length);
        Assert.All(loops, static step =>
        {
            Assert.Contains("PROJECTS: ${{ matrix.projects }}\n", step, StringComparison.Ordinal);
            Assert.DoesNotContain("\n        if:", step, StringComparison.Ordinal);
        });
        Assert.Contains("dotnet build \"$p\"", loops[0], StringComparison.Ordinal);
        Assert.Contains("dotnet test \"$p\"", loops[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bash deploy/remote-deploy.test.sh")]
    [InlineData("bash deploy/resolve-features.test.sh")]
    [InlineData("bash tests/deploy/run.sh")]
    public void EachDeployTestRunsInOneShardThatExists(string command)
    {
        string workflow = Workflow();
        List<string> steps = [.. Steps(Job(workflow, "test"))];
        string step = Assert.Single(steps, s => s.Contains($"run: {command}\n", StringComparison.Ordinal));

        _ = Assert.Single(Regex.Matches(workflow, Regex.Escape(command), RegexOptions.None, TimeSpan.FromSeconds(1)));
        Match condition = ShardCondition().Match(step);
        Assert.True(condition.Success, $"'{command}' must run in one named shard.");
        Shard shard = Assert.Single(Shards(workflow), s => s.Name == condition.Groups["shard"].Value);

        // The identity volume test builds on the postgres image, so the shard pulls it, with retries, before.
        string pull = Assert.Single(steps, static s => s.Contains("name: Pull the images of the deploy tests\n", StringComparison.Ordinal));
        Assert.Equal(shard.Name, ShardCondition().Match(pull).Groups["shard"].Value);
        Assert.Contains("run: bash tests/deploy/pull-images.sh $IMAGES\n", pull, StringComparison.Ordinal);
        Assert.Contains("postgres:", shard.Images, StringComparison.Ordinal);
        Assert.True(steps.IndexOf(pull) < steps.FindIndex(static s => s.Contains("run: bash tests/deploy/run.sh\n", StringComparison.Ordinal)));
    }

    [Fact]
    public void AShardWithImagesPullsThemBeforeItsTests()
    {
        string step = Assert.Single(
            Steps(Job(Workflow(), "test")),
            static s => s.Contains("name: Pull the images of the tests\n", StringComparison.Ordinal));

        Assert.Contains("\n        if: matrix.images != ''\n", step, StringComparison.Ordinal);
        Assert.Contains("run: bash tests/deploy/pull-images.sh --reaper $IMAGES\n", step, StringComparison.Ordinal);
    }

    /// <summary>Runs the gate's own script, with the results and flags a run of the workflow would give it.</summary>
    [Fact]
    public void TheGateFailsWhenAnyJobFailsIsCancelledOrIsSkippedAlthoughItsChangesWereFound()
    {
        if (OperatingSystem.IsWindows())
        {
            // The gate is a bash script on Ubuntu; a Linux shard runs this test.
            return;
        }

        string workflow = Workflow();
        string gate = Job(workflow, "gate");
        string[] jobs = [.. JobKeys(workflow).Where(static key => key is not ("changes" or "gate"))];
        Dictionary<string, string> flags = jobs.ToDictionary(
            static key => key,
            key => JobCondition().Match(Job(workflow, key)).Groups["flag"].Value,
            StringComparer.Ordinal);

        Assert.Contains("\n    if: always()\n", gate, StringComparison.Ordinal);
        Assert.Equal(
            JobKeys(workflow).Where(static key => key != "gate").Order(StringComparer.Ordinal),
            Needs().Match(gate).Groups["needs"].Value.Split(", ").Order(StringComparer.Ordinal));
        Assert.All(flags.Values, static flag => Assert.NotEmpty(flag));
        Assert.All(["windows", "windows-client"], key => Assert.Equal("code", flags[key]));

        Dictionary<string, string> succeeded = jobs.Append("changes").ToDictionary(static key => key, static _ => "success", StringComparer.Ordinal);
        HashSet<string> everything = new(flags.Values, StringComparer.Ordinal);
        Assert.Equal(0, RunGate(gate, everything, succeeded));
        Assert.Equal(0, RunGate(gate, [], jobs.ToDictionary(static key => key, static _ => "skipped", StringComparer.Ordinal), changes: "success"));
        Assert.Equal(1, RunGate(gate, everything, succeeded, changes: "failure"));

        // Each flag alone: a job is wanted by its own flag and by no other.
        foreach (string flag in everything)
        {
            Dictionary<string, string> only = succeeded.ToDictionary(
                static r => r.Key,
                r => r.Key == "changes" || flags[r.Key] == flag ? "success" : "skipped",
                StringComparer.Ordinal);
            Assert.True(RunGate(gate, [flag], only) == 0, $"CI gate failed a run of the {flag} jobs alone.");
        }

        foreach (string job in jobs)
        {
            foreach (string result in new[] { "failure", "cancelled", "skipped" })
            {
                Dictionary<string, string> one = new(succeeded, StringComparer.Ordinal) { [job] = result };
                Assert.True(RunGate(gate, everything, one) == 1, $"CI gate passed with {job}: {result}.");
            }
        }
    }

    [Fact]
    public void AProjectAddedToNoneOrTwiceIsReported()
    {
        Assert.Empty(Misplaced(["a", "b"], ["b", "a"]));
        Assert.Equal(["new: 0"], Misplaced(["a", "new"], ["a"]));
        Assert.Equal(["a: 2"], Misplaced(["a"], ["a", "a"]));
        Assert.Equal(["gone: not a test project"], Misplaced(["a"], ["a", "gone"]));
    }

    private static List<string> Misplaced(IReadOnlyCollection<string> projects, IEnumerable<string> placed)
    {
        ILookup<string, string> runs = placed.ToLookup(static p => p, StringComparer.Ordinal);
        return
        [
            .. projects.Where(p => runs[p].Count() != 1).Select(p => $"{p}: {runs[p].Count().ToString(CultureInfo.InvariantCulture)}"),
            .. runs.Select(static g => g.Key).Where(p => !projects.Contains(p)).Select(static p => $"{p}: not a test project"),
        ];
    }

    private static List<string> TestProjects()
    {
        List<string> projects =
        [
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "tests"), "*.csproj", SearchOption.AllDirectories)
                .Where(static path => File.ReadAllText(path).Contains("\"Microsoft.NET.Test.Sdk\"", StringComparison.Ordinal))
                .Select(RepositoryLayout.Relative),
        ];
        Assert.NotEmpty(projects);
        return projects;
    }

    private static bool HasIntegrationTests(string project)
    {
        string directory = Path.GetDirectoryName(Path.Combine(RepositoryLayout.Root, project))!;
        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Any(static file => IntegrationTrait().IsMatch(File.ReadAllText(file)));
    }

    private static string Workflow()
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "ci.yml")).ReplaceLineEndings("\n");

    private static List<string> JobKeys(string workflow)
        => [.. JobKey().Matches(workflow[workflow.IndexOf("\njobs:\n", StringComparison.Ordinal)..]).Select(static m => m.Groups["key"].Value)];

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

    private static IEnumerable<(string Name, string Text)> WindowsJobs(string workflow)
        => JobKeys(workflow)
            .Select(key => (Name: key, Text: Job(workflow, key)))
            .Where(static job => job.Text.Contains("\n    runs-on: windows-latest\n", StringComparison.Ordinal));

    private static IEnumerable<string> Steps(string job)
        => job.Split("\n      - ").Skip(1).Select(static step => step + "\n");

    private static IEnumerable<(string Project, string Arguments)> TestLines(string job)
        => TestLine().Matches(job).Select(static m => (m.Groups["project"].Value, m.Groups["arguments"].Value));

    private static List<Shard> Shards(string workflow)
        => [.. ShardEntry().Matches(Job(workflow, "test")).Select(static m => new Shard(
            m.Groups["name"].Value,
            int.Parse(m.Groups["expected"].Value, CultureInfo.InvariantCulture),
            m.Groups["images"].Value,
            m.Groups["projects"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)))];

    private static int RunGate(string gate, HashSet<string> flags, Dictionary<string, string> results, string? changes = null)
    {
        const string marker = "\n        run: |\n";
        ProcessStartInfo start = new("bash") { RedirectStandardOutput = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(gate[(gate.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..]);

        foreach (Match variable in GateVariable().Matches(gate))
        {
            string job = variable.Groups["job"].Value;
            start.Environment[variable.Groups["name"].Value] = variable.Groups["flag"].Success
                ? (flags.Contains(variable.Groups["flag"].Value) ? "true" : "false")
                : job == "changes" && changes is not null ? changes : results.GetValueOrDefault(job, string.Empty);
        }

        using Process bash = Process.Start(start)!;
        _ = bash.StandardOutput.ReadToEnd();
        Assert.True(bash.WaitForExit(TimeSpan.FromSeconds(30)), "The gate script did not end.");
        return bash.ExitCode;
    }

    private sealed record Shard(string Name, int Expected, string Images, IReadOnlyList<string> Projects);

    [GeneratedRegex(@"^  (?<key>[a-z0-9-]+):$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobKey();

    [GeneratedRegex(@"^ +- shard:", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ShardStart();

    [GeneratedRegex(@"- shard: (?<name>\S+)\n +expected: (?<expected>\d+)\n(?: +images: (?<images>.+)\n)? +projects: (?<projects>.+)\n", RegexOptions.CultureInvariant)]
    private static partial Regex ShardEntry();

    [GeneratedRegex(@"^ +dotnet test (?<project>tests/\S+\.csproj)(?<arguments>.*)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex TestLine();

    [GeneratedRegex(@"\n        if: matrix\.shard == '(?<shard>[^']+)'\n", RegexOptions.CultureInvariant)]
    private static partial Regex ShardCondition();

    [GeneratedRegex(@"\n    if: needs\.changes\.outputs\.(?<flag>\w+) == 'true'\n", RegexOptions.CultureInvariant)]
    private static partial Regex JobCondition();

    [GeneratedRegex(@"\n    needs: \[(?<needs>[^\]]+)\]\n", RegexOptions.CultureInvariant)]
    private static partial Regex Needs();

    [GeneratedRegex(@"^ +(?<name>\w+): \$\{\{ needs\.(?<job>[\w-]+)\.(?:result|outputs\.(?<flag>\w+)) \}\}$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex GateVariable();

    [GeneratedRegex(@"\[Trait\(""Category"", ""Integration""\)\]", RegexOptions.CultureInvariant)]
    private static partial Regex IntegrationTrait();
}
