// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the highest-sequence read of the local store to one row, so a conversation sync never loads message payloads for it.
/// File-based on purpose: the architecture project does not reference the UI storage project.
/// </summary>
public sealed class ClientSyncHotPathStructureTests
{
    [Fact]
    public void SqliteStore_HighestRoomSeq_ReadsOneRowWithoutPayloads()
    {
        string sqlite = Slice(Read("ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs"), "GetHighestRoomSeqAsync(");
        Assert.Contains("ORDER BY room_seq DESC LIMIT 1", sqlite, StringComparison.Ordinal);
        Assert.DoesNotContain("payload", sqlite, StringComparison.Ordinal);
        Assert.DoesNotContain("Deserialize", sqlite, StringComparison.Ordinal);
    }

    // Returns the text from the method declaration (the occurrence followed by a newline-opened body) to the next member.
    private static string Slice(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, signature);
        return source[start..end];
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar))).ReplaceLineEndings("\n");
}
