// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The shell restores sessions as it starts, and a session registers for push only when a token source is installed by
/// then. A push or a token rotation starts a phone process without its screen, so a phone head installs the source where
/// every process passes before the shell: <c>CustomizeAppBuilder</c>. Read as text on purpose: the phone heads are built
/// only with their workloads, and no test on the build agents can start them.
/// </summary>
public sealed partial class PhonePushSourceStructureTests
{
    [Fact]
    public void PhoneHeads_InstallThePushSourceBeforeTheShellStarts_AndNowhereElse()
    {
        List<string> misplaced = [];
        HashSet<string> installed = new(StringComparer.Ordinal);
        foreach (string head in (string[])["Nx.Android", "Nx.iOS"])
        {
            string folder = Path.Combine(RepositoryLayout.Root, "app", head);
            foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                string source = File.ReadAllText(file);
                (int start, int end) = BodyOfCustomizeAppBuilder(source);
                foreach (Match assignment in Assignment().Matches(source))
                {
                    if (assignment.Index > start && assignment.Index < end)
                    {
                        _ = installed.Add(head + " " + assignment.Groups["member"].Value);
                    }
                    else
                    {
                        misplaced.Add(RepositoryLayout.Relative(file) + ": " + assignment.Value);
                    }
                }
            }
        }

        Assert.True(misplaced.Count == 0, "Install the push source and application id in CustomizeAppBuilder: " + string.Join("; ", misplaced));
        Assert.Equal(
            ["Nx.Android AppId", "Nx.Android TokenSource", "Nx.iOS AppId", "Nx.iOS TokenSource"],
            installed.Order(StringComparer.Ordinal));
    }

    private static (int Start, int End) BodyOfCustomizeAppBuilder(string source)
    {
        Match method = Method().Match(source);
        if (!method.Success)
        {
            return (-1, -1);
        }

        int start = source.IndexOf('{', method.Index);
        int depth = 0;
        for (int i = start; i < source.Length; i++)
        {
            depth += source[i] == '{' ? 1 : source[i] == '}' ? -1 : 0;
            if (depth == 0)
            {
                return (start, i);
            }
        }

        return (-1, -1);
    }

    [GeneratedRegex(@"override\s+AppBuilder\s+CustomizeAppBuilder\s*\(")]
    private static partial Regex Method();

    [GeneratedRegex(@"PushRegistrationHost\.(?<member>TokenSource|AppId)\s*=(?!=)")]
    private static partial Regex Assignment();
}
