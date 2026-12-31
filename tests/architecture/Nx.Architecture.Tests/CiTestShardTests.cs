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
/// once on each system, by <c>scripts/test-in-parts.py</c>, and <c>CI gate</c> answers for every job.
/// </summary>
public sealed partial class CiTestShardTests
{
    private const string WithoutIntegration = "--without-integration";
    // The one job the gate does not wait for: it follows the gate, to report on it.
    private const string Report = "daily-report";

    [Fact]
    public void EveryTestProjectIsInExactlyOneLinuxShard()
    {
        string workflow = Workflow();
        List<Shard> shards = Shards(workflow);

        // An entry the pattern does not read would leave its projects unchecked.
        Assert.Equal(ShardStart().Count(workflow), shards.Count);
        Assert.Empty(Misplaced(TestProjects(), shards.SelectMany(static s => s.Projects)));
    }

    [Fact]
    public void EveryTestProjectIsInExactlyOneWindowsJob()
    {
        IEnumerable<string> run = WindowsRuns(Workflow()).SelectMany(static run => run.Projects);

        Assert.Empty(Misplaced(TestProjects(), run));
    }

    [Fact]
    public void WindowsFiltersOutTheIntegrationTestsAndNothingElse()
    {
        string workflow = Workflow();

        // The script adds the one filter CiTestPartsTests reads; no step writes a filter of its own, and Linux asks for none.
        Assert.DoesNotContain("--filter", workflow, StringComparison.Ordinal);
        Assert.All(ShardJobs(workflow), key => Assert.DoesNotContain(WithoutIntegration, Job(workflow, key), StringComparison.Ordinal));
        List<string> unfiltered = [.. WindowsRuns(workflow).Where(static run => !run.Filtered).SelectMany(static run => run.Projects)];
        Assert.DoesNotContain(unfiltered, HasIntegrationTests);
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

            // The installer's job runs no test project as a whole, in no part and on no list of them: its scripts are the
            // check, and each step takes its script's result.
            if (name == "windows-installer")
            {
                continue;
            }

            // The script is the whole of its step, so its result is the step's.
            string run = Assert.Single(Steps(text), static s => s.Contains("test-in-parts.py", StringComparison.Ordinal));
            Assert.Matches(ScriptStep(), run);
            Assert.DoesNotContain("\n        if:", run, StringComparison.Ordinal);
        }

        foreach (string key in ShardJobs(workflow))
        {
            string job = Job(workflow, key);
            string build = Assert.Single(Steps(job), static s => s.Contains("dotnet build \"$p\"", StringComparison.Ordinal));
            Assert.Contains("set -euo pipefail\n          for p in $PROJECTS; do\n", build, StringComparison.Ordinal);
            // A shard builds what it tests: its test projects, or the list it names instead, which holds them.
            Assert.Matches(@"PROJECTS: \$\{\{ (matrix\.build \|\| )?matrix\.projects \}\}\n", build);
            Assert.Equal(job.Contains("\n            build: ", StringComparison.Ordinal), build.Contains("matrix.build", StringComparison.Ordinal));
            Assert.DoesNotContain("\n        if:", build, StringComparison.Ordinal);

            string test = Assert.Single(Steps(job), static s => s.Contains("test-in-parts.py", StringComparison.Ordinal));
            Assert.Contains("PROJECTS: ${{ matrix.projects }}\n", test, StringComparison.Ordinal);
            Assert.Contains("\n        run: python3 -I scripts/test-in-parts.py $PROJECTS\n", test, StringComparison.Ordinal);
            Assert.DoesNotContain("\n        if:", test, StringComparison.Ordinal);
        }

        Assert.All(Shards(workflow), static shard => Assert.True(
            shard.Build.Count == 0 || shard.Build.Contains("tests/Nx.Tests.slnx") || shard.Projects.All(shard.Build.Contains),
            $"Shard '{shard.Name}' does not build every project it tests."));
    }

    [Fact]
    public void ThePublishThatMustFailStillRuns()
    {
        const string run = "run: bash tests/deploy/aot-guard.test.sh\n";
        string job = JobWith(Workflow(), run);
        string step = Assert.Single(Steps(job), static s => s.Contains(run, StringComparison.Ordinal));
        string shard = ShardCondition().Match(step).Groups["shard"].Value;

        _ = Assert.Single(ShardsIn(job), s => s.Name == shard);
    }

    [Fact]
    public void PushesToMasterShareOneGroupAndCancelNothing()
    {
        string workflow = Workflow();

        // A group of its own for each commit would let every push run, however soon the next one follows.
        Assert.Contains("\nconcurrency:\n", workflow, StringComparison.Ordinal);
        Assert.Contains("\n  group: ci-${{ github.ref }}-${{ github.event_name }}\n", workflow, StringComparison.Ordinal);
        Assert.Contains("\n  cancel-in-progress: ${{ github.event_name == 'pull_request' }}\n", workflow, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bash deploy/remote-deploy.test.sh")]
    [InlineData("bash deploy/resolve-features.test.sh")]
    [InlineData("bash tests/deploy/run.sh")]
    public void EachDeployTestRunsInOneShardThatExists(string command)
    {
        string workflow = Workflow();
        string job = JobWith(workflow, $"run: {command}\n");
        List<string> steps = [.. Steps(job)];
        string step = Assert.Single(steps, s => s.Contains($"run: {command}\n", StringComparison.Ordinal));

        _ = Assert.Single(Regex.Matches(workflow, Regex.Escape(command), RegexOptions.None, TimeSpan.FromSeconds(1)));
        Match condition = ShardCondition().Match(step);
        Assert.True(condition.Success, $"'{command}' must run in one named shard.");
        Shard shard = Assert.Single(ShardsIn(job), s => s.Name == condition.Groups["shard"].Value);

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
        string workflow = Workflow();
        List<string> withImages = [.. ShardJobs(workflow).Where(key => ShardsIn(Job(workflow, key)).Any(static s => s.Images.Length > 0))];

        Assert.NotEmpty(withImages);
        foreach (string key in withImages)
        {
            string step = Assert.Single(
                Steps(Job(workflow, key)),
                static s => s.Contains("name: Pull the images of the tests\n", StringComparison.Ordinal));
            Assert.Contains("\n        if: matrix.images != ''\n", step, StringComparison.Ordinal);
            Assert.Contains("run: bash tests/deploy/pull-images.sh --reaper $IMAGES\n", step, StringComparison.Ordinal);
        }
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
        string[] jobs = [.. JobKeys(workflow).Where(static key => key is not ("changes" or "gate" or Report))];
        Dictionary<string, string> flags = jobs.ToDictionary(
            static key => key,
            key => JobCondition().Match(Job(workflow, key)).Groups["flag"].Value,
            StringComparer.Ordinal);

        Assert.Contains("\n    if: always()\n", gate, StringComparison.Ordinal);
        // Every job but the report, which follows the gate.
        Assert.Equal(
            JobKeys(workflow).Where(static key => key is not ("gate" or Report)).Order(StringComparer.Ordinal),
            Needs().Match(gate).Groups["needs"].Value.Split(", ").Order(StringComparer.Ordinal));
        Assert.Contains("\n    needs: [gate]\n", Job(workflow, Report), StringComparison.Ordinal);
        Assert.All(flags.Values, static flag => Assert.NotEmpty(flag));
        Assert.Equal(
            ("code", "server", "client", "windows_all", "windows_client"),
            (flags["test"], flags["test-server"], flags["test-ui"], flags["windows"], flags["windows-client"]));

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

        // An empty flag is not "false": the jobs it stands for are skipped and nothing else would say so.
        foreach (string flag in everything)
        {
            Dictionary<string, string> skipped = succeeded.ToDictionary(
                static r => r.Key,
                r => r.Key != "changes" && flags[r.Key] == flag ? "skipped" : "success",
                StringComparer.Ordinal);
            HashSet<string> others = [.. everything.Where(f => f != flag)];
            Assert.True(RunGate(gate, others, skipped) == 0, $"The control for an empty {flag} failed.");
            Assert.True(RunGate(gate, others, skipped, empty: flag) == 1, $"CI gate passed with an empty {flag}.");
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
    public void OnlyTheReportMayWriteAndItChecksNothingOut()
    {
        string workflow = Workflow();
        string report = Job(workflow, Report);

        Assert.Contains("\n    permissions:\n      issues: write\n    steps:\n", report, StringComparison.Ordinal);
        Assert.DoesNotContain("uses:", report, StringComparison.Ordinal);
        // Not the workflow's own permissions either, and no job's but the report's.
        Assert.DoesNotContain("write-all", workflow, StringComparison.Ordinal);
        Assert.Equal(["issues: write"], Regex.Matches(workflow, @"^ +[a-z-]+: write$", RegexOptions.Multiline, TimeSpan.FromSeconds(1))
            .Select(static m => m.Value.Trim()));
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

    private static IEnumerable<(IReadOnlyList<string> Projects, bool Filtered)> WindowsRuns(string workflow)
        => WindowsJobs(workflow)
            .SelectMany(static job => Steps(job.Text))
            .Select(static step => ScriptStep().Match(step))
            .Where(static match => match.Success)
            .Select(static match => (
                (IReadOnlyList<string>)match.Groups["projects"].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                match.Groups["filter"].Success));

    private static IEnumerable<string> ShardJobs(string workflow)
        => JobKeys(workflow).Where(key => ShardStart().IsMatch(Job(workflow, key)));

    /// <summary>The one job with this text.</summary>
    private static string JobWith(string workflow, string text)
        => Assert.Single(JobKeys(workflow).Select(key => Job(workflow, key)), job => job.Contains(text, StringComparison.Ordinal));

    private static List<Shard> Shards(string workflow)
        => [.. ShardJobs(workflow).SelectMany(key => ShardsIn(Job(workflow, key)))];

    private static List<Shard> ShardsIn(string job)
        => [.. ShardEntry().Matches(job).Select(static m => new Shard(
            m.Groups["name"].Value,
            m.Groups["images"].Value,
            m.Groups["projects"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            m.Groups["build"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)))];

    private static int RunGate(string gate, HashSet<string> flags, Dictionary<string, string> results, string? changes = null, string? empty = null)
    {
        const string marker = "\n        run: |\n";
        ProcessStartInfo start = new("bash") { RedirectStandardOutput = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(gate[(gate.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..]);

        foreach (Match variable in GateVariable().Matches(gate))
        {
            string job = variable.Groups["job"].Value;
            start.Environment[variable.Groups["name"].Value] = variable.Groups["flag"].Success
                ? variable.Groups["flag"].Value == empty ? string.Empty : flags.Contains(variable.Groups["flag"].Value) ? "true" : "false"
                : job == "changes" && changes is not null ? changes : results.GetValueOrDefault(job, string.Empty);
        }

        using Process bash = Process.Start(start)!;
        _ = bash.StandardOutput.ReadToEnd();
        Assert.True(bash.WaitForExit(TimeSpan.FromSeconds(30)), "The gate script did not end.");
        return bash.ExitCode;
    }

    private sealed record Shard(string Name, string Images, IReadOnlyList<string> Projects, IReadOnlyList<string> Build);

    [GeneratedRegex(@"^  (?<key>[a-z0-9-]+):$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobKey();

    [GeneratedRegex(@"^ +- shard:", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ShardStart();

    [GeneratedRegex(@"- shard: (?<name>\S+)\n(?: +images: (?<images>.+)\n)? +projects: (?<projects>.+)\n(?:(?: +analyzers: .+\n)?(?: +build: (?<build>.+)\n)?)", RegexOptions.CultureInvariant)]
    private static partial Regex ShardEntry();

    [GeneratedRegex(@"\n        shell: bash\n        env:\n          PROJECTS: >-\n(?<projects>(?: {12}tests/\S+\.csproj\n)+)        run: python -I scripts/test-in-parts\.py (?<filter>--without-integration )?\$PROJECTS\n\n*$", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptStep();

    [GeneratedRegex(@"\n        if: matrix\.shard == '(?<shard>[^']+)'(?: && contains\(needs\.changes\.outputs\.shell, ',[a-z-]+,'\))?\n", RegexOptions.CultureInvariant)]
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
