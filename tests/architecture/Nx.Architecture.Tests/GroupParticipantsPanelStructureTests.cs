// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the read-only, in-memory-only participants panel (prompt 335). File-based: the architecture project does not reference the UI projects.</summary>
public sealed partial class GroupParticipantsPanelStructureTests
{
    private static readonly string[] s_stringKeys =
    [
        "GroupParticipantsHeader", "GroupParticipantsLoading", "GroupParticipantsEmpty", "GroupParticipantsError",
        "GroupParticipantsRetry", "GroupParticipantsCountFormat", "GroupParticipantsShownOnlyFormat", "GroupParticipantsPartialHint",
    ];

    [Fact]
    public void ParticipantViewModels_NeverLogOrPersist()
    {
        string[] forbidden =
        [
            "ILogger", "Logger", "Log.", "Debug.", "Trace.", "Console.", "Preferences", "SecureStorage", "LocalStore", "File.",
            "JsonSerializer", "Task.Run", "WorkspaceViewModel", "IUIDispatcher", "Dispatcher",
        ];
        foreach (string name in new[] { "GroupParticipantsViewModel.cs", "GroupParticipantItemViewModel.cs" })
        {
            string text = File.ReadAllText(WorkspaceFile(name));
            foreach (string token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), name + " contains " + token);
            }
        }

        string item = File.ReadAllText(WorkspaceFile("GroupParticipantItemViewModel.cs"));
        Assert.DoesNotMatch(PublicProviderId(), item);
        Assert.DoesNotMatch(FieldProviderId(), item);
    }

    [Fact]
    public void ParticipantNames_AreNotInTheLocalStoreOrRoomModels()
    {
        string storage = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Storage");
        foreach (string file in SourceFiles(storage))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("GroupParticipant", text, StringComparison.Ordinal);
            Assert.DoesNotContain("IGroupParticipantClient", text, StringComparison.Ordinal);
        }

        string room = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Models", "ConversationRoomItem.cs"));
        Assert.DoesNotContain("GroupParticipant", room, StringComparison.Ordinal);
    }

    [Fact]
    public void ParticipantsAreRequestedOnlyThroughTheViewModel()
    {
        string[] allowed =
        [
            "GroupParticipantsViewModel.cs", "ChannelMentionPickerViewModel.cs", "GroupParticipantSessionService.cs", "IGroupParticipantClient.cs",
            "IOmnichannelWorkspaceSession.cs", "ShowcaseWorkspaceSession.Omnichannel.cs", "SocketWorkspaceSession.cs", "WorkspaceViewModel.cs",
        ];
        List<string> offenders = [];
        foreach (string root in new[] { "ui", "app" })
        {
            foreach (string file in SourceFiles(Path.Combine(RepositoryLayout.Root, root)))
            {
                string text = File.ReadAllText(file);
                if (text.Contains("GroupParticipantClient", StringComparison.Ordinal) && Array.IndexOf(allowed, Path.GetFileName(file)) < 0)
                {
                    offenders.Add(Path.GetRelativePath(RepositoryLayout.Root, file));
                }
            }
        }

        Assert.True(offenders.Count == 0, "Second consumers of the participant client: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Section_IsReadOnly_AndUnbranded()
    {
        string axaml = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));
        int start = axaml.IndexOf("x:Name=\"GroupParticipantsSection\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = axaml.IndexOf("<!-- Internal Chat Exclusive Cards", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string section = axaml[start..end];

        foreach (string binding in new[] { "GroupParticipants.Items", "GroupParticipants.CountText", "GroupParticipants.PartialHint", "GroupParticipants.RetryCommand" })
        {
            Assert.Contains(binding, section, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Zalo", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ContextMenu", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Nx.Icon.", section, StringComparison.Ordinal);
        Assert.DoesNotContain("ProviderUserId", section, StringComparison.Ordinal);
        int commands = BindingCommand().Count(section);
        Assert.Equal(1, commands);
        Assert.Contains("Command=\"{Binding GroupParticipants.RetryCommand}\"", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Strings_ExistInBothLanguages_AndNameNoProvider()
    {
        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Resources", file));
            foreach (string key in s_stringKeys)
            {
                string marker = "<data name=\"" + key + "\"";
                int at = text.IndexOf(marker, StringComparison.Ordinal);
                Assert.True(at >= 0, file + " misses " + key);
                int close = text.IndexOf("</data>", at, StringComparison.Ordinal);
                Assert.DoesNotContain("Zalo", text[at..close], StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [GeneratedRegex(@"public\s+[^;{=(]*\bProviderUserId\b", RegexOptions.CultureInvariant)]
    private static partial Regex PublicProviderId();

    [GeneratedRegex(@"\b(?:private|internal|protected|readonly)\s+[^;{=(]*\b_?[pP]roviderUserId\b", RegexOptions.CultureInvariant)]
    private static partial Regex FieldProviderId();

    [GeneratedRegex("Command=\"\\{Binding", RegexOptions.CultureInvariant)]
    private static partial Regex BindingCommand();

    private static string WorkspaceFile(string name)
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace", name);

    private static IEnumerable<string> SourceFiles(string root)
    {
        char sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
                && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal)
                && !f.Contains(sep + "obj" + sep, StringComparison.Ordinal));
    }
}
