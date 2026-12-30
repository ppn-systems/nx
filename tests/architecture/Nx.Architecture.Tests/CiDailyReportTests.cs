// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// A red daily run says so in one issue. The job's own script runs here with a <c>gh</c> that records what it is asked.
/// </summary>
public sealed class CiDailyReportTests
{
    private const string Ours = "github-actions[bot]";

    // Lists the issues of the file; creating a label fails, as for one that exists; everything is recorded.
    private const string Stub = """
        #!/usr/bin/env python3
        import json, os, sys
        here = os.path.dirname(os.path.abspath(__file__))
        with open(os.path.join(here, "calls"), "a") as calls:
            calls.write(json.dumps(sys.argv[2:]) + "\n")
        if sys.argv[2].startswith("repos/o/r/issues?"):
            sys.stdout.write(open(os.path.join(here, "issues.json")).read())
        elif sys.argv[2] == "repos/o/r/labels":
            sys.exit(1)
        else:
            sys.stdout.write("{}")

        """;

    [Theory]
    [InlineData("schedule", "failure")]
    [InlineData("schedule", "cancelled")]
    public async Task ARedDailyRunOpensAnIssue(string eventName, string gate)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        List<string[]> calls = await ReportAsync(eventName, gate, []);

        string[] created = Assert.Single(calls, static c => c[0] == "repos/o/r/issues");
        Assert.Contains("labels[]=ci-daily", created);
        // The commit and the run, and no text of a log.
        Assert.Contains("body=The daily CI run is not green at abc: https://example.invalid/run/1", created);
        Assert.Contains(calls, static c => c[0] == "repos/o/r/labels" && c.Contains("name=ci-daily"));
    }

    [Fact]
    public async Task ARedDailyRunCommentsOnItsOpenIssue()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        List<string[]> calls = await ReportAsync("schedule", "failure", [(5, Ours)]);

        Assert.Equal(["repos/o/r/issues/5/comments"], Changes(calls));
    }

    [Theory]
    [InlineData("schedule")]
    [InlineData("workflow_dispatch")]
    public async Task AGreenRunClosesTheIssue(string eventName)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        List<string[]> calls = await ReportAsync(eventName, "success", [(5, Ours)]);

        Assert.Equal(["repos/o/r/issues/5/comments", "PATCH repos/o/r/issues/5"], Changes(calls));
        Assert.Contains(calls, static c => c.Contains("state=closed"));
    }

    [Theory]
    [InlineData("schedule", "success")]
    [InlineData("workflow_dispatch", "success")]
    [InlineData("workflow_dispatch", "failure")]
    public async Task NothingIsSaidOfAGreenRunWithoutAnIssueOrOfARedRunByHand(string eventName, string gate)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Empty(Changes(await ReportAsync(eventName, gate, [])));
    }

    /// <summary>Anyone may put the label on an issue: only the one the job opened is its own.</summary>
    [Theory]
    [InlineData("failure", "repos/o/r/labels repos/o/r/issues")]
    [InlineData("success", "")]
    public async Task AnIssueOfSomeoneElseIsLeftAlone(string gate, string changes)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        List<string[]> calls = await ReportAsync("schedule", gate, [(9, "someone")]);

        Assert.Equal(changes, string.Join(' ', Changes(calls)));
    }

    [Fact]
    public void TheReportFollowsEveryDailyRunAndARunByHandOnMaster()
    {
        string job = Job();

        Assert.Contains(
            "\n    if: always() && (github.event_name == 'schedule' || (github.event_name == 'workflow_dispatch' && github.ref == 'refs/heads/master'))\n",
            job,
            StringComparison.Ordinal);
        Assert.Contains("\n          GATE: ${{ needs.gate.result }}\n", job, StringComparison.Ordinal);
        Assert.Contains("\n  schedule:\n    # 02:41 in Vietnam.\n    - cron: \"41 19 * * *\"\n", Workflow(), StringComparison.Ordinal);
    }

    // What the script asks for besides the list of the issues.
    private static string[] Changes(List<string[]> calls)
        => [.. calls.Where(static c => !c[0].StartsWith("repos/o/r/issues?", StringComparison.Ordinal) && c[0] != "-X")
            .Select(static c => c[0])
            .Concat(calls.Where(static c => c[0] == "-X").Select(static c => $"{c[1]} {c[2]}"))];

    private static async Task<List<string[]>> ReportAsync(string eventName, string gate, (int Number, string Login)[] issues)
    {
        string folder = Directory.CreateTempSubdirectory("nx-report-").FullName;
        try
        {
            string path = CiChangeFlagTests.Equip(folder, Stub);
            string bin = Path.Combine(folder, "bin");
            await File.WriteAllTextAsync(
                Path.Combine(bin, "issues.json"),
                JsonSerializer.Serialize(issues.Select(static i => new { number = i.Number, user = new { login = i.Login } }))).ConfigureAwait(true);

            string job = Job();
            const string marker = "\n        run: |\n";
            _ = await CiChangeFlagTests.RunAsync(
                folder,
                job[(job.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..],
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["PATH"] = path,
                    ["EVENT_NAME"] = eventName,
                    ["REPOSITORY"] = "o/r",
                    ["GATE"] = gate,
                    ["SHA"] = "abc",
                    ["RUN_URL"] = "https://example.invalid/run/1",
                }).ConfigureAwait(true);

            string calls = Path.Combine(bin, "calls");
            return File.Exists(calls)
                ? [.. (await File.ReadAllLinesAsync(calls).ConfigureAwait(true)).Select(static line => JsonSerializer.Deserialize<string[]>(line)!)]
                : [];
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string Workflow()
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".github", "workflows", "ci.yml")).ReplaceLineEndings("\n");

    private static string Job()
    {
        Match job = Regex.Match(Workflow(), @"^  daily-report:\n(?:(?:    .*| *)\n?)*", RegexOptions.Multiline, TimeSpan.FromSeconds(1));

        Assert.True(job.Success, "No job 'daily-report' in the workflow.");
        return job.Value;
    }
}
