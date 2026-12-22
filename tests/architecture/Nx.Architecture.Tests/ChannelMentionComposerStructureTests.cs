// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the composer @mention wire behind one draft model and the picked names memory-only.</summary>
public sealed class ChannelMentionComposerStructureTests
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
    public void SendPathNoLongerHardcodesAnEmptyMentionList()
        => Assert.DoesNotContain("isInternalNote, [], ct", Read("app/Nx.Shell/Services/SocketWorkspaceSession.cs"), StringComparison.Ordinal);
}
