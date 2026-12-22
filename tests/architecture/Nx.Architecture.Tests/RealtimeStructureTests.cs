// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the realtime layer rules: group-name formats centralised in one file, type naming, and the Nalix layer
/// rule for application code.
/// </summary>
public sealed partial class RealtimeStructureTests
{
    private static string RealtimeFolder => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Realtime");

    [Fact]
    public void GroupNameLiterals_LiveOnlyInRealtimeGroupNames()
    {
        string serverRoot = Path.Combine(RepositoryLayout.Root, "server");
        List<string> offenders = [];
        foreach (string file in Directory.EnumerateFiles(serverRoot, "*.cs", SearchOption.AllDirectories))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            if (relative.EndsWith("Nx.Handlers/Realtime/RealtimeGroupNames.cs", StringComparison.Ordinal))
            {
                continue;
            }

            if (GroupNameLiteral().IsMatch(File.ReadAllText(file)))
            {
                offenders.Add(relative);
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void RealtimeTypes_HaveNoNxOrOmniPrefix()
    {
        foreach (string file in Directory.EnumerateFiles(RealtimeFolder, "*.cs"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            Assert.False(name.StartsWith("Nx", StringComparison.Ordinal), $"{name} must not start with Nx.");
            Assert.False(name.StartsWith("Omni", StringComparison.Ordinal) && !name.StartsWith("Omnichannel", StringComparison.Ordinal), $"{name} must not use the Omni prefix.");
        }

        Assembly handlers = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Handlers").Assembly;
        foreach (Type type in handlers.GetTypes().Where(t => t.Namespace == "Nx.Handlers.Realtime"))
        {
            Assert.False(type.Name.StartsWith("Nx", StringComparison.Ordinal), $"{type.Name} must not start with Nx.");
            Assert.False(OmniPrefix().IsMatch(type.Name), $"{type.Name} must not use the Omni prefix.");
        }
    }

    [Fact]
    public void ApplicationAndAbstractions_DoNotReferenceNalix()
    {
        string[] forbidden = ["using Nalix.Network", "using Nalix.Runtime", "using Nalix.Hosting"];
        List<string> offenders = [];
        foreach (string project in new[] { "Nx.Application", "Nx.Abstractions" })
        {
            string root = Path.Combine(RepositoryLayout.Root, "server", project);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = RepositoryLayout.Relative(file);
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                if (forbidden.Any(f => text.Contains(f, StringComparison.Ordinal)))
                {
                    offenders.Add(relative);
                }
            }
        }

        Assert.Empty(offenders);
    }

    [GeneratedRegex("\"omni-mgr:\"|\"omni-acct-mgr:\"|Concat\\(\"(omni|o|m|r):\"")]
    private static partial Regex GroupNameLiteral();

    [GeneratedRegex("^Omni(?!channel)")]
    private static partial Regex OmniPrefix();
}
