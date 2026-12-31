// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Storage;
using Xunit;

namespace Nx.Socket.Tests.Storage;

/// <summary>The copy of the reply to a deletion of files.</summary>
public sealed class SocketSessionFileDeletionTests
{
    [Fact]
    public void Deletion_KeepsEveryAnswerInItsPlace()
    {
        Guid gone = Guid.CreateVersion7();
        Guid held = Guid.CreateVersion7();
        using DeleteLibraryFilesReply reply = new()
        {
            Status = OpStatus.RateLimited,
            Items =
            [
                new LibraryDeletionWire { ObjectId = gone, Status = OpStatus.Ok },
                new LibraryDeletionWire { ObjectId = held, Status = OpStatus.Conflict },
            ],
            CopiesDeleted = 1,
            FreedBytes = 2,
            KeptElsewhere = true,
        };

        LibraryDeletionSnapshot deletion = FileLibrarySocketClient.ToDeletion(reply);

        Assert.Equal(
            (OpStatus.RateLimited, 1, 2L, true),
            (deletion.Status, deletion.CopiesDeleted, deletion.FreedBytes, deletion.KeptElsewhere));
        Assert.Equal(
            [new LibraryDeletionItemSnapshot(gone, OpStatus.Ok), new LibraryDeletionItemSnapshot(held, OpStatus.Conflict)],
            deletion.Items);
    }
}
