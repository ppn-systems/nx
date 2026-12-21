// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the composer @mention feature behind one policy, one draft model and one memory-only name store.</summary>
public sealed partial class ChannelMentionComposerStructureTests
{
    private const string DraftFile = "ui/Nx.UI.ViewModels/Workspace/ComposerMentionDraft.cs";

    private static readonly string[] s_newViewModelFiles =
    [
        DraftFile,
        "ui/Nx.UI.ViewModels/Workspace/ChannelMentionPickerViewModel.cs",
        "ui/Nx.UI.ViewModels/Workspace/ChannelMentionCandidateViewModel.cs",
    ];

    private static readonly string[] s_forbiddenForNames =
    [
        "ILogger", "Logger", "Log.", "Debug.", "Trace.", "Console.",
        "Preferences", "SecureStorage", "LocalStore", "File.", "JsonSerializer",
    ];

    [GeneratedRegex(@"@all", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AtAll();

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void MentionWireIsBuiltOnlyByTheDraftModel()
    {
        List<string> builders = [];
        foreach (string folder in new[] { "ui", "app" })
        {
            string root = Path.Combine(RepositoryLayout.Root, folder);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains("new ChannelMentionWire", StringComparison.Ordinal))
                {
                    builders.Add(relative);
                }
            }
        }

        Assert.Equal([DraftFile], builders);
    }

    [Fact]
    public void OnlyTheMentionPolicyReadsTheCapabilityTable()
    {
        foreach (string file in s_newViewModelFiles)
        {
            string text = Read(file);
            Assert.DoesNotContain("ChannelCapabilitiesTable", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ChannelKind", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PickerAndDraftNeverLogOrStoreNames()
    {
        foreach (string file in s_newViewModelFiles)
        {
            string text = Read(file);
            foreach (string token in s_forbiddenForNames)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), file + " must not contain " + token);
            }
        }
    }

    [Fact]
    public void NoAllMentionInTheNewFiles()
    {
        foreach (string file in s_newViewModelFiles.Append("ui/Nx.UI.Core/Channels/ChannelMentionPolicy.cs"))
        {
            string text = Read(file);
            Assert.DoesNotContain("MentionAll", text, StringComparison.Ordinal);
            Assert.DoesNotContain("\"all\"", text, StringComparison.Ordinal);
            Assert.False(AtAll().IsMatch(text), file + " must not handle @all");
        }
    }

    [Fact]
    public void SendPathNoLongerHardcodesAnEmptyMentionList()
        => Assert.DoesNotContain("isInternalNote, [], ct", Read("app/Nx.Shell/Services/SocketWorkspaceSession.cs"), StringComparison.Ordinal);

    [Fact]
    public void SessionInterfaceRequiresChannelMentions()
    {
        string text = Read("ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs");
        Assert.Contains("IReadOnlyList<ChannelMentionWire> channelMentions,", text, StringComparison.Ordinal);
        Assert.DoesNotContain("channelMentions =", text, StringComparison.Ordinal);
        Assert.Contains("bool mentionAll,", text, StringComparison.Ordinal);
        Assert.DoesNotContain("mentionAll =", text, StringComparison.Ordinal);
    }
}
