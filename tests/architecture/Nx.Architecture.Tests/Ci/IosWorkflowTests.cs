// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Ci;

/// <summary>
/// GitHub's Macs are often busy, so one workflow asks for one, <c>ios.yml</c>, and nothing waits for it. A Mac in another
/// workflow, or a workflow that calls, starts or follows that one, would make its result wait for a Mac again.
/// </summary>
public sealed partial class IosWorkflowTests
{
    private const string Ios = "ios.yml";

    [Fact]
    public void OnlyTheIosWorkflowAsksForAMac()
    {
        Dictionary<string, string> workflows = Workflows();

        Assert.Matches(MacRunner(), workflows[Ios]);
        Assert.All(
            workflows.Where(static workflow => workflow.Key != Ios),
            static workflow => Assert.False(MacRunner().IsMatch(workflow.Value), $"{workflow.Key} names a macOS runner: only {Ios} may."));
    }

    [Fact]
    public void TheIosWorkflowStartsByHandAndByItsScheduleOnly()
        => Assert.Equal(["schedule", "workflow_dispatch"], Keys(Workflows()[Ios], "on").Order(StringComparer.Ordinal));

    [Fact]
    public void NoWorkflowCallsStartsOrFollowsTheIosWorkflow()
    {
        Dictionary<string, string> workflows = Workflows();
        string name = WorkflowName().Match(workflows[Ios]).Groups["name"].Value;

        Assert.NotEmpty(name);
        // A call or a start names the file, workflow_run names the workflow.
        Assert.All(
            workflows.Where(static workflow => workflow.Key != Ios),
            workflow =>
            {
                Assert.DoesNotContain(Ios, workflow.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(name, workflow.Value, StringComparison.OrdinalIgnoreCase);
            });
    }

    /// <summary>A job without a limit holds a runner for six hours.</summary>
    [Fact]
    public void EveryJobOfTheIosWorkflowHasATimeLimit()
    {
        string workflow = Workflows()[Ios];
        string[] jobs = [.. Keys(workflow, "jobs")];

        Assert.NotEmpty(jobs);
        Assert.All(jobs, job => Assert.Matches(
            new Regex($@"\n  {Regex.Escape(job)}:\n(?:    .*\n| *\n)*?    timeout-minutes: \d+\n", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)),
            workflow));
    }

    /// <summary>The workflows by file name, without their comment lines.</summary>
    private static Dictionary<string, string> Workflows()
        => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, ".github", "workflows"))
            .Where(static file => Path.GetExtension(file) is ".yml" or ".yaml")
            .ToDictionary(
                static file => Path.GetFileName(file),
                static file => string.Concat(File.ReadAllLines(file)
                    .Where(static line => !line.TrimStart().StartsWith('#'))
                    .Select(static line => line + "\n")),
                StringComparer.Ordinal);

    /// <summary>The keys directly under a key of the top level.</summary>
    private static IEnumerable<string> Keys(string workflow, string section)
    {
        string[] lines = workflow.Split('\n');
        int start = Array.IndexOf(lines, $"{section}:");

        Assert.True(start >= 0, $"No block '{section}:' in the workflow.");
        return lines.Skip(start + 1)
            .TakeWhile(static line => line.Length == 0 || line[0] == ' ')
            .Where(static line => line.Length > 2 && line.StartsWith("  ", StringComparison.Ordinal) && line[2] != ' ')
            .Select(static line => line.Trim().Split(':')[0]);
    }

    [GeneratedRegex(@"\bmacos\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MacRunner();

    [GeneratedRegex(@"^name: (?<name>.+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex WorkflowName();
}
