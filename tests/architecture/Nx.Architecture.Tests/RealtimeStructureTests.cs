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
/// Enforces the split realtime layer: a thin <c>RealtimePublisher</c> facade over four narrow collaborators,
/// group-name formats centralised in one file, small files, and the Nalix layer rule for application code.
/// </summary>
public sealed partial class RealtimeStructureTests
{
    private const int FacadeMaxLines = 210;

    private static readonly (string File, int MaxLines)[] s_collaboratorCaps =
    [
        ("ConnectionGroupMembership.cs", 170),
        ("ChatRealtimeNotifier.cs", 170),
        ("RoomTimelineDispatch.cs", 100),
        ("SessionRealtimeControl.cs", 140),
        ("ConversationAudienceFanOut.cs", 130),
        ("RealtimeGroupNames.cs", 30),
        ("RealtimeCollaborators.cs", 50),
        ("OmnichannelRealtimeNotifier.cs", 380),
        ("RealtimeFailureLog.cs", 120),
        ("ManagersOnlyAudienceResolver.cs", 40),
        ("RoomPresenceNotifier.cs", 110),
    ];

    private static readonly string[] s_facadeForbidden =
    [
        "ILogger",
        "PacketFactory",
        "IConnection ",
        "\"omni",
        "\"o:\"",
        "\"m:\"",
        "\"r:\"",
    ];

    private static string RealtimeFolder => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Realtime");

    [Fact]
    public void RealtimePublisher_IsAThinFacade()
    {
        string facade = Path.Combine(RealtimeFolder, "RealtimePublisher.cs");
        Assert.True(File.Exists(facade), "RealtimePublisher.cs must exist.");

        string text = File.ReadAllText(facade);
        int lines = File.ReadLines(facade).Count();
        Assert.True(lines <= FacadeMaxLines, $"RealtimePublisher.cs has {lines} lines (max {FacadeMaxLines}).");
        Assert.False(TryOrCatchKeyword().IsMatch(text), "RealtimePublisher must not contain try/catch.");
        foreach (string word in s_facadeForbidden)
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RealtimeCollaborators_StaySmall()
    {
        foreach ((string file, int max) in s_collaboratorCaps)
        {
            string path = Path.Combine(RealtimeFolder, file);
            Assert.True(File.Exists(path), $"{file} must exist.");
            int lines = File.ReadLines(path).Count();
            Assert.True(lines <= max, $"{file} has {lines} lines (max {max}).");
        }
    }

    [Fact]
    public void RealtimeCollaborators_ImplementOnlyTheirOwnInterface()
    {
        Assembly handlers = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Handlers").Assembly;

        AssertSurface(handlers, "ConnectionGroupMembership", ["IRealtimeGroupManager"], 4);
        AssertSurface(handlers, "ChatRealtimeNotifier", ["IChatRealtimeNotifier"], 5);
        AssertSurface(handlers, "SessionRealtimeControl", ["ISessionRealtimeControl"], 3);
        AssertSurface(handlers, "OmnichannelRealtimeNotifier", ["IOmnichannelRealtimeNotifier"], 10);
    }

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

    private static void AssertSurface(Assembly assembly, string typeName, string[] expectedInterfaces, int expectedPublicMethods)
    {
        Type type = assembly.GetTypes().Single(t => t.Name == typeName && t.Namespace == "Nx.Handlers.Realtime");
        string[] domainInterfaces =
        [
            .. type.GetInterfaces()
                .Where(i => i.Namespace is "Nx.Abstractions.Realtime" or "Nx.Abstractions.Omnichannel")
                .Select(i => i.Name)
                .OrderBy(n => n, StringComparer.Ordinal),
        ];
        Assert.Equal(expectedInterfaces.OrderBy(n => n, StringComparer.Ordinal), domainInterfaces);

        int declared = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Length;
        Assert.Equal(expectedPublicMethods, declared);
    }

    [GeneratedRegex(@"\b(try|catch)\b")]
    private static partial Regex TryOrCatchKeyword();

    [GeneratedRegex("\"omni-mgr:\"|\"omni-acct-mgr:\"|Concat\\(\"(omni|o|m|r):\"")]
    private static partial Regex GroupNameLiteral();

    [GeneratedRegex("^Omni(?!channel)")]
    private static partial Regex OmniPrefix();
}
