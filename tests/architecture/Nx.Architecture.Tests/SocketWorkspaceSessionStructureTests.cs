// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Caps the size of the <c>SocketWorkspaceSession</c> facade partials so extracted concerns cannot grow back, and
/// keeps the extracted collaborators small and free of back-references to the facade. File-based on purpose: the
/// architecture project does not reference <c>Nx.Shell</c>.
/// </summary>
public sealed partial class SocketWorkspaceSessionStructureTests
{
    // Measured after prompt 85 (lines counted as '\n'); lower these when you extract more, never raise them.
    private static readonly Dictionary<string, int> s_partialLines = new(StringComparer.Ordinal)
    {
        ["SocketWorkspaceSession.cs"] = 559,
        ["SocketWorkspaceSession.ChannelContacts.cs"] = 24,
        ["SocketWorkspaceSession.ChannelGuards.cs"] = 26,
        ["SocketWorkspaceSession.Connection.cs"] = 81,
        ["SocketWorkspaceSession.Contacts.cs"] = 56,
        ["SocketWorkspaceSession.LocalCache.cs"] = 85,
        ["SocketWorkspaceSession.Management.cs"] = 189,
        ["SocketWorkspaceSession.Omnichannel.cs"] = 360,
        ["SocketWorkspaceSession.QuickReplies.cs"] = 42,
        ["SocketWorkspaceSession.Tags.cs"] = 39,
    };

    // Measured line counts; keys use '/' for sub-folders of the services folder.
    private static readonly Dictionary<string, int> s_collaboratorLines = new(StringComparer.Ordinal)
    {
        ["QuickReplySessionService.cs"] = 270,
        ["ContactSessionService.cs"] = 107,
        ["ProfileSessionService.cs"] = 105,
        ["RoomManagementSessionService.cs"] = 293,
        ["SocketCallGuard.cs"] = 38,
        ["Abstractions/IWorkspaceSessionState.cs"] = 22,
        ["ChannelRoomStore.cs"] = 113,
        ["TagSessionService.cs"] = 278,
        ["ChannelContactSessionService.cs"] = 111,
        ["ChannelAccountRegistry.cs"] = 122,
        ["MemberDirectoryService.cs"] = 118,
        ["OmnichannelColorMapper.cs"] = 52,
    };

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "SocketWorkspaceSession",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
        "ILogger",
        "SynchronizationContext",
        "ConfigureAwait(true)",
        "Subscribe",
        "IUIDispatcher",
    ];

    private static readonly string[] s_forwardingPartials =
    [
        "SocketWorkspaceSession.Management.cs",
        "SocketWorkspaceSession.QuickReplies.cs",
        "SocketWorkspaceSession.Contacts.cs",
        "SocketWorkspaceSession.Tags.cs",
        "SocketWorkspaceSession.ChannelContacts.cs",
    ];

    private static string ServicesFolder
        => Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services");

    [Fact]
    public void SocketWorkspaceSession_PartialsStayWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] onDisk = [.. Directory.GetFiles(ServicesFolder, "SocketWorkspaceSession*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        int total = 0;
        foreach (string name in onDisk)
        {
            if (!s_partialLines.TryGetValue(name, out int cap))
            {
                violations.Add($"{name}: not a pinned partial; extract into a collaborator instead of adding a partial.");
                continue;
            }

            int lines = CountLines(File.ReadAllText(Path.Combine(ServicesFolder, name)));
            total += lines;
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }
        }

        if (total > s_partialLines.Values.Sum())
        {
            violations.Add($"Total {total} exceeds the pinned sum {s_partialLines.Values.Sum()}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Collaborators_AreSmallAndDoNotReferenceTheFacade()
    {
        List<string> violations = [];
        foreach ((string name, int cap) in s_collaboratorLines)
        {
            string path = CollaboratorPath(name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing.");
                continue;
            }

            string text = File.ReadAllText(path);
            int lines = CountLines(text);
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }

            foreach (string token in s_forbiddenInCollaborators.Where(t => text.Contains(t, StringComparison.Ordinal)))
            {
                violations.Add($"{name}: contains forbidden token '{token}'.");
            }

            if (FacadeInterface().IsMatch(text))
            {
                violations.Add($"{name}: references IWorkspaceSession.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ForwardingPartials_ContainNoLogic()
    {
        List<string> violations = [];
        Regex logic = ForwardingLogic();
        foreach (string name in s_forwardingPartials)
        {
            string text = File.ReadAllText(Path.Combine(ServicesFolder, name));
            foreach (Match match in logic.Matches(text))
            {
                violations.Add($"{name}: contains '{match.Value.Trim()}'.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void NewTypes_HaveNoNxOrCorePrefix()
    {
        List<string> violations = [];
        foreach (string name in s_collaboratorLines.Keys)
        {
            string text = File.ReadAllText(CollaboratorPath(name));
            foreach (Match match in DeclaredType().Matches(text))
            {
                string type = match.Groups["name"].Value;
                if (type.StartsWith("Nx", StringComparison.Ordinal)
                    || type.StartsWith("Core", StringComparison.Ordinal)
                    || type.EndsWith("Core", StringComparison.Ordinal)
                    || type.EndsWith("Admin", StringComparison.Ordinal))
                {
                    violations.Add($"{name}: type '{type}' uses a forbidden Nx/Core/Admin affix.");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static string CollaboratorPath(string name)
        => Path.Combine(ServicesFolder, name.Replace('/', Path.DirectorySeparatorChar));

    private static int CountLines(string text) => text.Count(c => c == '\n');

    [GeneratedRegex(@"\bIWorkspaceSession\b")]
    private static partial Regex FacadeInterface();

    [GeneratedRegex(@"\b(await |async |try\b|lock \(|_socket\b|_store\b)")]
    private static partial Regex ForwardingLogic();

    [GeneratedRegex(@"\b(?:class|interface|record|struct|enum)\s+(?<name>\w+)")]
    private static partial Regex DeclaredType();
}
