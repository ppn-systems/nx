// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Deployment;

/// <summary>The services of <c>deploy/docker-compose.yml</c>, read as text.</summary>
internal static partial class ComposeFile
{
    public static string Service(string name)
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml");
        int start = compose.IndexOf("\n  " + name + ":", StringComparison.Ordinal);
        Assert.True(start >= 0, "service not found: " + name);
        start++;
        Match next = NextServiceLine().Match(compose, start + 3);
        return next.Success ? compose[start..next.Index] : compose[start..];
    }

    public static HashSet<string> EnvironmentKeys(string block)
    {
        string[] lines = block.Split('\n');
        int env = Array.FindIndex(lines, l => l.TrimEnd() == "    environment:");
        Assert.True(env >= 0, "no environment block");
        HashSet<string> keys = new(StringComparer.Ordinal);
        for (int i = env + 1; i < lines.Length && (lines[i].StartsWith("      ", StringComparison.Ordinal) || lines[i].Trim().Length == 0); i++)
        {
            string line = lines[i];
            if (line.StartsWith("      ", StringComparison.Ordinal) && !line.TrimStart().StartsWith('#') && line.Contains(':', StringComparison.Ordinal))
            {
                _ = keys.Add(line.Trim().Split(':')[0]);
            }
        }

        return keys;
    }

    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();
}

/// <summary>The workflows under <c>.github/workflows</c>, read as text.</summary>
internal static class WorkflowFile
{
    public static string Read(string name = "ci.yml")
        => RepositoryLayout.ReadText(Path.Combine(".github", "workflows", name)).ReplaceLineEndings("\n");

    public static string Job(string workflow, string key)
    {
        Match job = Regex.Match(
            workflow,
            $@"^  {Regex.Escape(key)}:\n(?:(?:    .*|  #.*| *)\n)*",
            RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        Assert.True(job.Success, $"No job '{key}' in the workflow.");
        return job.Value;
    }
}
