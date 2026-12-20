// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the Contacts rebuild gate: the sidebar refresh rebuilds Contacts only through the input signature.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class ContactsRebuildGateStructureTests
{
    private const string WorkspaceDir = "ui/Nx.UI.ViewModels/Workspace";

    private static readonly string[] s_allowedPartials =
    [
        "WorkspaceViewModel.Avatars.cs",
        "WorkspaceViewModel.Composer.cs",
        "WorkspaceViewModel.Connection.cs",
        "WorkspaceViewModel.Contacts.cs",
        "WorkspaceViewModel.Details.cs",
        "WorkspaceViewModel.Modals.cs",
        "WorkspaceViewModel.Omnichannel.cs",
        "WorkspaceViewModel.RoomModals.cs",
        "WorkspaceViewModel.Sidebar.cs",
        "WorkspaceViewModel.Timeline.cs",
        "WorkspaceViewModel.cs",
    ];

    [Fact]
    public void RefreshConversationList_DoesNotCallContactsRebuildViewsUnconditionally()
    {
        string source = Read(WorkspaceDir + "/WorkspaceViewModel.Sidebar.cs");
        int start = source.IndexOf("private void RefreshConversationList()", StringComparison.Ordinal);
        Assert.True(start >= 0, "RefreshConversationList not found.");
        int end = source.IndexOf("\n    private ", start + 10, StringComparison.Ordinal);
        string body = end > start ? source[start..end] : source[start..];

        Assert.DoesNotContain("Contacts.RebuildViews(", body, StringComparison.Ordinal);
        Assert.Contains("RefreshContactsIfInputsChanged(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ContactsRebuildViews_OnlyCalledFromGateLocaleAndFriendRefresh()
    {
        string root = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels");
        HashSet<string> allowed = new(StringComparer.Ordinal)
        {
            "WorkspaceViewModel.Sidebar.cs",
            "WorkspaceViewModel.cs",
            "ContactsViewModel.cs",
        };

        List<string> offenders = [];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            string name = Path.GetFileName(file);
            if (File.ReadAllText(file).Contains(".RebuildViews(", StringComparison.Ordinal) && !allowed.Contains(name))
            {
                offenders.Add(name);
            }
        }

        Assert.True(offenders.Count == 0, "Unexpected Contacts.RebuildViews callers: " + string.Join(", ", offenders));
    }

    [Fact]
    public void ContactsInputSignature_CoversEveryContactsInput()
    {
        string source = Read(WorkspaceDir + "/ContactsInputSignature.cs");

        foreach (string required in new[] { "LastActivityAtUtc", "PeerMemberId", "RoomIds", "AvatarObjectId", "MemberCount", "Title", "TicksPerMinute" })
        {
            Assert.Contains(required, source, StringComparison.Ordinal);
        }

        foreach (string forbidden in new[] { "UnreadCount", "MentionCount", "LastSeq", "LastMessagePreview" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WorkspaceViewModel_PartialSetIsUnchanged()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");
        List<string> actual = [];
        foreach (string file in Directory.EnumerateFiles(dir, "WorkspaceViewModel*.cs", SearchOption.TopDirectoryOnly))
        {
            actual.Add(Path.GetFileName(file));
        }

        actual.Sort(StringComparer.Ordinal);
        List<string> expected = [.. s_allowedPartials];
        expected.Sort(StringComparer.Ordinal);
        Assert.Equal(expected, actual);
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}
