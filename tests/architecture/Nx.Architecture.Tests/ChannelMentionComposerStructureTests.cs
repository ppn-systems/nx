// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The composer mention picker and draft never log or store the picked member names.</summary>
public sealed class ChannelMentionComposerStructureTests
{
    private static readonly string[] s_mentionViewModelFiles =
    [
        "ui/Nx.UI.ViewModels/Workspace/Composer/ComposerMentionDraft.cs",
        "ui/Nx.UI.ViewModels/Workspace/Composer/ChannelMentionPickerViewModel.cs",
        "ui/Nx.UI.ViewModels/Workspace/Composer/ChannelMentionCandidateViewModel.cs",
    ];

    private static readonly string[] s_forbiddenForNames =
    [
        "ILogger", "Logger", "Log.", "Debug.", "Trace.", "Console.",
        "Preferences", "SecureStorage", "LocalStore", "File.", "JsonSerializer",
    ];

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void MentionPickerAndDraft_NeverLogOrStoreMemberNames()
    {
        foreach (string file in s_mentionViewModelFiles)
        {
            string text = Read(file);
            foreach (string token in s_forbiddenForNames)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), file + " must not contain " + token);
            }
        }
    }
}
