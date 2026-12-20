// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the placement and the single-source rules of the Zalo agent recall client. File-based: the architecture project does not reference the UI projects.</summary>
public sealed class ChannelRecallClientStructureTests
{
    [Fact]
    public void RecallRow_PrecedesDeleteForMe_InBothMessageMenus()
    {
        string xaml = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Components", "Views", "ConversationTimelineView.axaml"));
        const string Recall = "Command=\"{Binding RecallMessageCommand}\"";
        const string Delete = "Command=\"{Binding DeleteForMeCommand}\"";

        int[] recalls = Indexes(xaml, Recall);
        int[] deletes = Indexes(xaml, Delete);

        Assert.Equal(2, recalls.Length);
        Assert.Equal(2, deletes.Length);
        for (int i = 0; i < deletes.Length; i++)
        {
            Assert.True(recalls[i] < deletes[i], "Recall must precede delete-for-me in menu " + i);
        }
    }

    [Fact]
    public void ChannelRecall_UsesTheChannelPacketOnly()
    {
        string service = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services", "ChannelRecallSessionService.cs"));
        string policy = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Timeline", "MessageActionPolicy.cs"));

        Assert.Contains("RecallChannelMessageAsync(", service, StringComparison.Ordinal);
        Assert.DoesNotContain(".RecallMessageAsync(", service, StringComparison.Ordinal);
        Assert.Contains("ChannelCapabilitiesTable.For(", service, StringComparison.Ordinal);
        Assert.Contains("ChannelCapabilitiesTable.For(", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloPersonal", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloPersonal", policy, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelRecall_RulesLiveOnlyInThePolicy()
    {
        string[] dirs =
        [
            Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace"),
            Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services"),
        ];
        foreach (string file in dirs.SelectMany(static d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories)))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("ChannelRecallWindow", text, StringComparison.Ordinal);
            // Unrelated 24 h constants exist (e.g. mute delay); only recall code must not repeat the window.
            if (text.Contains("Recall", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("FromHours(24)", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SocketSession_HasNoSecondRecallSender()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "client", "Nx.Socket", "Session");
        int declarations = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Sum(static f => Indexes(File.ReadAllText(f), "Task<OpStatus> RecallChannelMessageAsync(").Length);

        Assert.Equal(1, declarations);
    }

    private static int[] Indexes(string text, string needle)
    {
        System.Collections.Generic.List<int> found = [];
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            found.Add(index);
            index += needle.Length;
        }

        return [.. found];
    }
}
