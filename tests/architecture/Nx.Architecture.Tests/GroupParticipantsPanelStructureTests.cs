// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Group participant names are personal data: the client never logs or persists them.</summary>
public sealed class GroupParticipantsPanelStructureTests
{
    [Fact]
    public void ParticipantViewModels_NeverLogOrPersist()
    {
        string[] forbidden =
        [
            "ILogger", "Logger", "Log.", "Debug.", "Trace.", "Console.", "Preferences", "SecureStorage", "LocalStore", "File.",
            "JsonSerializer",
        ];
        foreach (string name in new[] { "GroupParticipantsViewModel.cs", "GroupParticipantItemViewModel.cs" })
        {
            string text = File.ReadAllText(WorkspaceFile(name));
            foreach (string token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), name + " contains " + token);
            }
        }
    }

    [Fact]
    public void ParticipantNames_AreNeverPersistedByTheLocalStore()
    {
        string storage = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Storage");
        foreach (string file in SourceFiles(storage))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("GroupParticipant", text, StringComparison.Ordinal);
            Assert.DoesNotContain("IGroupParticipantClient", text, StringComparison.Ordinal);
        }
    }

    private static string WorkspaceFile(string name)
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace", "Omnichannel", name);

    private static IEnumerable<string> SourceFiles(string root)
    {
        char sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
                && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal)
                && !f.Contains(sep + "obj" + sep, StringComparison.Ordinal));
    }
}
