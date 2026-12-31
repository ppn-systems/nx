// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests.Ci;

/// <summary>
/// A push to <c>master</c> runs no test that its pull requests already ran, and only when GitHub's records prove it.
/// The step's own script and <c>scripts/ci-proof.py</c> run here in a temporary repository, with a <c>gh</c> that
/// answers from a file. One case is accepted; each other one breaks one condition and has to run everything.
/// </summary>
public sealed class CiPushProofTests : IDisposable
{
    private const string Repository = "o/r";
    private const string Workflow = ".github/workflows/ci.yml";
    private const string Git = "git -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false";

    // Answers one endpoint with its text; a list gives its first entry once. An endpoint without an answer is an error.
    private const string Stub = """
        #!/usr/bin/env python3
        import json, os, sys
        file = os.path.join(os.path.dirname(os.path.abspath(__file__)), "answers.json")
        answers = json.load(open(file))
        answer = answers.get(sys.argv[2]) if sys.argv[1] == "api" else None
        if isinstance(answer, list):
            first = answer.pop(0)
            answers[sys.argv[2]] = answer if len(answer) > 1 else answer[0]
            json.dump(answers, open(file, "w"))
            answer = first
        if answer is None:
            sys.stderr.write("no answer\n")
            sys.exit(1)
        sys.stdout.write(answer)

        """;

    private static readonly string[] s_everything = ["code", "client", "server", "smoke", "satellite_smoke", "android_apk", "installer", "windows_client"];

    private readonly string _folder = Directory.CreateTempSubdirectory("nx-proof-").FullName;
    private readonly Dictionary<string, object> _answers = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, object?>> _masterRuns = [];
    private readonly Dictionary<string, Pull> _pulls = new(StringComparer.Ordinal);
    private string _wait = "0";
    private bool _prepared;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task ACommitWithTheTreeOfAGreenPullRequestIsNotTestedAgain()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync("server/Nx.Host/A.cs");
        _ = this.Proves(commit, 7);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log, "smoke", "satellite_smoke");
        Assert.Contains($"{commit}: proven by #7, run 700\n", log, StringComparison.Ordinal);
    }

    /// <summary>The image caches are written for what changed since the base, and for nothing else.</summary>
    [Fact]
    public async Task AProvenPushOfTheClientRunsNoJobAtAll()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = this.Proves(await this.AfterGreenRunAsync("ui/Nx.UI.Core/A.cs"), 7);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log);
    }

    [Theory]
    [InlineData("no pull request", "0 merged pull requests")]
    [InlineData("two pull requests", "2 merged pull requests")]
    [InlineData("not merged", "0 merged pull requests")]
    [InlineData("merged as another commit", "0 merged pull requests")]
    [InlineData("base is not master", "its base is not master")]
    [InlineData("fork", "its head is not in this repository")]
    [InlineData("deleted fork", "its head is not in this repository")]
    [InlineData("base changed", "its base was changed")]
    [InlineData("base changed by GitHub", "its base was changed")]
    [InlineData("base changed, second page of events", "its base was changed")]
    [InlineData("head one commit behind", "does not contain the parent")]
    [InlineData("other tree", "is not the tree of the commit")]
    [InlineData("no run", "its head has no run")]
    [InlineData("run of another repository", "its head has no run")]
    [InlineData("run of another workflow", "its head has no run")]
    [InlineData("newest run failed after a green one", "is not green")]
    [InlineData("newest run still running", "is not green")]
    [InlineData("run of a branch named master", "is for another branch")]
    [InlineData("second pull request with the same head", "another pull request of its branch")]
    public async Task ACommitThatIsNotProvenRunsEverything(string broken, string condition)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync("server/Nx.Host/A.cs");
        Pull pull = this.Proves(commit, 7);
        this.Break(pull, broken);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRunsEverything(flags, log);
        Assert.Contains($"{commit}: not proven: ", log, StringComparison.Ordinal);
        Assert.Contains(condition, log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("newest run is red", "is not green")]
    [InlineData("no run", "no finished run on master")]
    [InlineData("only runs of pull requests from a branch named master", "no finished run on master")]
    [InlineData("only runs of a fork", "no finished run on master")]
    [InlineData("head of the run is not in the history", "is not an earlier commit")]
    [InlineData("head of the run is the pushed commit", "is not an earlier commit")]
    [InlineData("head of the run is beside the first parents", "is not an earlier commit")]
    public async Task APushWithoutAGreenBaseRunsEverything(string broken, string condition)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync("server/Nx.Host/A.cs");
        _ = this.Proves(commit, 7);
        switch (broken)
        {
            case "newest run is red":
                _masterRuns.Add(Run(2, await this.HeadAsync("HEAD^1"), "push", "failure"));
                break;
            case "no run":
                _masterRuns.Clear();
                break;
            case "only runs of pull requests from a branch named master":
                _masterRuns[0]["event"] = "pull_request";
                break;
            case "only runs of a fork":
                _masterRuns[0]["head_repository"] = new { full_name = "other/r" };
                break;
            case "head of the run is not in the history":
                _masterRuns[0]["head_sha"] = new string('1', 40);
                break;
            case "head of the run is the pushed commit":
                _masterRuns[0]["head_sha"] = commit;
                break;
            default:
                string side = await this.ShellAsync($"{Git} commit-tree -p HEAD^1 -m side HEAD^{{tree}}");
                string merged = await this.ShellAsync($"{Git} commit-tree -p HEAD -p {side} -m merge HEAD^{{tree}}");
                _ = await this.ShellAsync($"git reset -q --hard {merged}");
                _masterRuns[0]["head_sha"] = side;
                break;
        }

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRunsEverything(flags, log);
        Assert.Contains(condition, log, StringComparison.Ordinal);
    }

    /// <summary>A newer run that says nothing about the code does not hide the base.</summary>
    [Theory]
    [InlineData("push", "cancelled", "master")]
    [InlineData("pull_request", "failure", "master")]
    public async Task ACancelledRunAndAPullRequestRunAreNoBase(string eventName, string conclusion, string branch)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = this.Proves(await this.AfterGreenRunAsync("ui/A.cs"), 7);
        Dictionary<string, object?> newer = Run(2, new string('1', 40), eventName, conclusion);
        newer["head_branch"] = branch;
        _masterRuns.Add(newer);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log);
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".github/actions/setup-dotnet/action.yml")]
    [InlineData("scripts/ci-other.py")]
    [InlineData("scripts/test-in-parts.py")]
    [InlineData("Directory.Packages.props")]
    [InlineData("nuget.config")]
    [InlineData("global.json")]
    public async Task AProvenChangeToWhatRunsTheTestsRunsEverything(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = this.Proves(await this.AfterGreenRunAsync(path), 7);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRunsEverything(flags, log);
        Assert.Contains($"changed since the base: {path}\n", log, StringComparison.Ordinal);
    }

    /// <summary>Every endpoint the proof asks, answering with an error, with nothing and with a page.</summary>
    [Theory]
    [InlineData("actions/workflows/ci.yml/runs?branch")]
    [InlineData("/pulls?per_page")]
    [InlineData("/events?")]
    [InlineData("compare/")]
    [InlineData("git/commits/")]
    [InlineData("runs?head_sha")]
    [InlineData("pulls?state=all")]
    public async Task AnAnswerThatCannotBeReadRunsEverything(string endpoint)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = this.Proves(await this.AfterGreenRunAsync("server/A.cs"), 7);
        await this.PrepareAsync();
        string asked = Assert.Single(_answers.Keys, key => key.Contains(endpoint, StringComparison.Ordinal));
        object good = _answers[asked];

        foreach (string? answer in new[] { null, string.Empty, "<!DOCTYPE html><title>502</title>", "{\"message\": \"Server Error\"}" })
        {
            if (answer is null)
            {
                _ = _answers.Remove(asked);
            }
            else
            {
                _answers[asked] = answer;
            }

            (Dictionary<string, string> flags, string log) = await this.PushAsync();

            AssertRunsEverything(flags, log);
            _answers[asked] = good;
        }

        (Dictionary<string, string> control, string proven) = await this.PushAsync();
        AssertRuns(control, proven, "smoke", "satellite_smoke");
    }

    /// <summary>GitHub links a new commit to its pull request a moment after the push.</summary>
    [Fact]
    public async Task ALinkThatComesLateIsWaitedFor()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync("ui/A.cs");
        _ = this.Proves(commit, 7);
        await this.PrepareAsync();
        string asked = $"repos/{Repository}/commits/{commit}/pulls?per_page=100&page=1";
        _answers[asked] = new[] { "[]", (string)_answers[asked] };
        _wait = "1";

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log);
    }

    /// <summary>GitHub drops a waiting push, so the next one answers for both.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EveryCommitSinceTheBaseIsAskedFor(bool both)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string first = await this.AfterGreenRunAsync("server/Nx.Host/A.cs");
        if (both)
        {
            _ = this.Proves(first, 7);
        }
        else
        {
            this.Links(first);
        }

        string second = await this.CommitAsync("ui/A.cs");
        _ = this.Proves(second, 8);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        Assert.Contains($"{second}: proven by #8, run 800\n", log, StringComparison.Ordinal);
        if (both)
        {
            // The images of the dropped push are built although the pushed commit touches none.
            AssertRuns(flags, log, "smoke", "satellite_smoke");
            Assert.Contains($"{first}: proven by #7, run 700\n", log, StringComparison.Ordinal);
        }
        else
        {
            AssertRunsEverything(flags, log);
            Assert.Contains($"{first}: not proven: ", log, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The run of a documentation pull request is green without a test, so it proves nothing: the pushed commit runs the
    /// tests of the light shard, which read every text file.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APushedDocumentationCommitRunsTheLightTests(bool onTopOfAProvenOne)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync(onTopOfAProvenOne ? "server/Nx.Host/A.cs" : "docs/a.md");
        if (onTopOfAProvenOne)
        {
            _ = this.Proves(commit, 7);
            commit = await this.CommitAsync("docs/a.md");
        }

        _ = this.Proves(commit, 8);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log, onTopOfAProvenOne ? ["code", "smoke", "satellite_smoke"] : ["code"]);
        Assert.Contains($"{commit}: documentation\n", log, StringComparison.Ordinal);
    }

    /// <summary>No pull request tests a change to a deploy workflow, which the deploy script tests read.</summary>
    [Theory]
    [InlineData(".github/workflows/deploy.yml", false, "code", "server")]
    [InlineData(".github/workflows/deploy-admin.yml", false, "code", "server")]
    [InlineData(".github/workflows/deploy.yml", true, "server", null)]
    public async Task AChangedDeployWorkflowRunsTheDeployTests(string workflow, bool provenOnTop, string first, string? second)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = await this.AfterGreenRunAsync(workflow);
        if (provenOnTop)
        {
            _ = this.Proves(await this.CommitAsync("ui/A.cs"), 7);
        }

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRuns(flags, log, second is null ? [first] : [first, second]);
    }

    /// <summary>A pull request that also changes code of one side ran the tests of that side only.</summary>
    [Theory]
    [InlineData(".github/workflows/deploy.yml")]
    [InlineData(".github/workflows/deploy-admin.yml")]
    public async Task AProvenCommitThatChangesADeployWorkflowRunsTheDeployTests(string workflow)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = this.Proves(await this.AfterGreenRunAsync("ui/A.cs", workflow).ConfigureAwait(true), 7);

        (Dictionary<string, string> flags, string log) = await this.PushAsync().ConfigureAwait(true);

        AssertRuns(flags, log, "server");
    }

    /// <summary>A file of docs/ that a project embeds is code, whose pull request has to prove it.</summary>
    [Fact]
    public async Task AnEmbeddedFileOfTheDocumentationNeedsAProof()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string commit = await this.AfterGreenRunAsync("docs/assets/zalo.png");
        this.Links(commit);

        (Dictionary<string, string> flags, string log) = await this.PushAsync();

        AssertRunsEverything(flags, log);
    }

    private static void AssertRuns(Dictionary<string, string> flags, string log, params string[] wanted)
    {
        string set = string.Join(' ', flags.Where(static f => f.Value == "true").Select(static f => f.Key).Order(StringComparer.Ordinal));
        Assert.True(set == string.Join(' ', wanted.Order(StringComparer.Ordinal)), $"Flags set: '{set}'.\n{log}");
    }

    // Without the server tests on Windows, which no push runs; the Android head is compiled by the emulator job.
    private static void AssertRunsEverything(Dictionary<string, string> flags, string log)
        => AssertRuns(flags, log, [.. s_everything]);

    private static Dictionary<string, object?> Run(int number, string head, string eventName, string conclusion)
        => new(StringComparer.Ordinal)
        {
            ["id"] = number * 100,
            ["run_number"] = number,
            ["event"] = eventName,
            ["status"] = "completed",
            ["conclusion"] = conclusion,
            ["head_sha"] = head,
            ["head_branch"] = "master",
            ["head_repository"] = new { full_name = Repository },
            ["path"] = Workflow,
        };

    private static string Json(object value) => JsonSerializer.Serialize(value);

    /// <summary>A repository with a green push run at its first commit, and one commit after it that changes files.</summary>
    private async Task<string> AfterGreenRunAsync(params string[] paths)
    {
        _ = await this.ShellAsync($"git init -q -b master . && {Git} commit -q --allow-empty -m base").ConfigureAwait(true);
        _masterRuns.Add(Run(1, await this.HeadAsync("HEAD").ConfigureAwait(true), "push", "success"));
        return await this.CommitAsync(paths).ConfigureAwait(true);
    }

    private async Task<string> CommitAsync(params string[] paths)
    {
        foreach (string path in paths)
        {
            _ = await this.ShellAsync($"mkdir -p \"$(dirname '{path}')\" && echo x >> '{path}' && git add -- '{path}'").ConfigureAwait(true);
        }

        _ = await this.ShellAsync($"{Git} commit -q -m change").ConfigureAwait(true);
        return await this.HeadAsync("HEAD").ConfigureAwait(true);
    }

    private Task<string> HeadAsync(string revision) => this.ShellAsync($"git rev-parse {revision}");

    private async Task<string> ShellAsync(string command)
        => (await CiChangeFlagTests.RunAsync(_folder, command, new Dictionary<string, string>(StringComparer.Ordinal)).ConfigureAwait(true)).Trim();

    /// <summary>The answers that say: no pull request is linked to this commit.</summary>
    private void Links(string commit)
        => _answers[$"repos/{Repository}/commits/{commit}/pulls?per_page=100&page=1"] = "[]";

    private Pull Proves(string commit, int number)
    {
        Pull pull = new(commit, number, new string((char)('a' + (number % 6)), 40), $"feat/{number.ToString(CultureInfo.InvariantCulture)}-x");
        pull.Runs = [this.PullRun(pull, 1, "success")];
        _pulls[commit] = pull;
        return pull;
    }

    private void Break(Pull pull, string how)
    {
        switch (how)
        {
            case "no pull request":
                pull.Linked = 0;
                break;
            case "two pull requests":
                pull.Linked = 2;
                break;
            case "not merged":
                pull.MergedAt = null;
                break;
            case "merged as another commit":
                pull.MergedAs = new string('1', 40);
                break;
            case "base is not master":
                pull.Base = "feat/other";
                break;
            case "fork":
                pull.HeadRepository = new { full_name = "other/r" };
                break;
            case "deleted fork":
                pull.HeadRepository = null;
                break;
            case "base changed":
                pull.Events = ["labeled", "base_ref_changed"];
                break;
            case "base changed by GitHub":
                pull.Events = ["automatic_base_change_succeeded"];
                break;
            case "base changed, second page of events":
                pull.Events = [.. Enumerable.Repeat("labeled", 100), "base_ref_changed"];
                break;
            case "head one commit behind":
                pull.MergeBase = new string('1', 40);
                break;
            case "other tree":
                pull.Tree = new string('1', 40);
                break;
            case "no run":
                pull.Runs = [];
                break;
            case "run of another repository":
                pull.Runs[0]["head_repository"] = new { full_name = "other/r" };
                break;
            case "run of another workflow":
                pull.Runs[0]["path"] = ".github/workflows/other.yml";
                break;
            case "newest run failed after a green one":
                pull.Runs.Add(this.PullRun(pull, 9, "failure"));
                break;
            case "newest run still running":
                Dictionary<string, object?> running = this.PullRun(pull, 9, "success");
                running["status"] = "in_progress";
                running["conclusion"] = null;
                pull.Runs.Add(running);
                break;
            case "run of a branch named master":
                Dictionary<string, object?> other = this.PullRun(pull, 9, "success");
                other["head_branch"] = "master";
                pull.Runs.Add(other);
                break;
            case "second pull request with the same head":
                pull.Others = [new { number = 8, head = new { sha = pull.Head } }];
                break;
            default:
                Assert.Fail($"No way to break '{how}'.");
                break;
        }
    }

    private Dictionary<string, object?> PullRun(Pull pull, int order, string conclusion)
    {
        Dictionary<string, object?> run = Run(pull.Number + order, pull.Head, "pull_request", conclusion);
        run["id"] = (pull.Number * 100) + order - 1;
        run["head_branch"] = pull.Branch;
        return run;
    }

    private void WriteRuns()
    {
        _answers[$"repos/{Repository}/actions/workflows/ci.yml/runs?branch=master&status=completed&per_page=100"] =
            Json(new { workflow_runs = _masterRuns });

        foreach (Pull pull in _pulls.Values)
        {
            string at = $"repos/{Repository}";
            object found = new
            {
                number = pull.Number,
                merged_at = pull.MergedAt,
                merge_commit_sha = pull.MergedAs,
                @base = new { @ref = pull.Base },
                head = new { sha = pull.Head, @ref = pull.Branch, repo = pull.HeadRepository },
            };
            _answers[$"{at}/commits/{pull.Commit}/pulls?per_page=100&page=1"] = Json(Enumerable.Repeat(found, pull.Linked));
            foreach ((string[] page, int index) in pull.Events.Chunk(100).DefaultIfEmpty([]).Select(static (page, i) => (page, i + 1)))
            {
                _answers[$"{at}/issues/{pull.Number}/events?per_page=100&page={index}"] = Json(page.Select(static e => new { @event = e }));
            }

            string parent = pull.Parent!;
            _answers[$"{at}/compare/{parent}...{pull.Head}?per_page=1"] = Json(new { merge_base_commit = new { sha = pull.MergeBase ?? parent } });
            _answers[$"{at}/git/commits/{pull.Head}"] = Json(new { tree = new { sha = pull.Tree } });
            _answers[$"{at}/actions/workflows/ci.yml/runs?head_sha={pull.Head}&event=pull_request&per_page=100"] = Json(new { workflow_runs = pull.Runs });
            _answers[$"{at}/pulls?state=all&head=o:{Uri.EscapeDataString(pull.Branch)}&per_page=100&page=1"] =
                Json(pull.Others.Prepend(new { number = pull.Number, head = new { sha = pull.Head } }));
        }
    }

    /// <summary>The answers GitHub would give, once; a test changes them after this.</summary>
    private async Task PrepareAsync()
    {
        if (_prepared)
        {
            return;
        }

        foreach (Pull pull in _pulls.Values)
        {
            pull.Parent = await this.HeadAsync($"{pull.Commit}^1").ConfigureAwait(true);
            pull.Tree ??= await this.HeadAsync($"{pull.Commit}^{{tree}}").ConfigureAwait(true);
        }

        this.WriteRuns();
        _prepared = true;
    }

    /// <summary>Runs the step as a push does, with what GitHub would answer.</summary>
    private async Task<(Dictionary<string, string> Flags, string Log)> PushAsync()
    {
        await this.PrepareAsync().ConfigureAwait(true);
        string path = CiChangeFlagTests.Equip(_folder, Stub);
        await File.WriteAllTextAsync(Path.Combine(_folder, "bin", "answers.json"), Json(_answers)).ConfigureAwait(true);
        string output = Path.Combine(_folder, "output");
        await File.WriteAllTextAsync(output, string.Empty).ConfigureAwait(true);

        string log = await CiChangeFlagTests.RunAsync(
            _folder,
            CiChangeFlagTests.DetectScript(),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["EVENT_NAME"] = "push",
                ["GITHUB_OUTPUT"] = output,
                ["GITHUB_REPOSITORY"] = Repository,
                ["NX_PROOF_WAIT_SECONDS"] = _wait,
                ["PATH"] = path,
            }).ConfigureAwait(true);

        Dictionary<string, string> flags = await CiChangeFlagTests.FlagsAsync(output).ConfigureAwait(true);
        Assert.Equal("false", flags["windows_all"]);
        // Not jobs of their own: android_apk and mobile say which job compiles the head.
        foreach (string other in new[] { "windows_all", "mobile", "android" })
        {
            _ = flags.Remove(other);
        }

        return (flags, log);
    }

    private sealed class Pull(string commit, int number, string head, string branch)
    {
        public string Commit { get; } = commit;

        public int Number { get; } = number;

        public string Head { get; } = head;

        public string Branch { get; } = branch;

        public string? Parent { get; set; }

        public string? Tree { get; set; }

        public string? MergeBase { get; set; }

        public string? MergedAt { get; set; } = "2026-01-01T00:00:00Z";

        public string MergedAs { get; set; } = commit;

        public string Base { get; set; } = "master";

        public object? HeadRepository { get; set; } = new { full_name = Repository };

        public int Linked { get; set; } = 1;

        public string[] Events { get; set; } = ["labeled", "merged"];

        public List<Dictionary<string, object?>> Runs { get; set; } = [];

        public object[] Others { get; set; } = [];
    }
}
