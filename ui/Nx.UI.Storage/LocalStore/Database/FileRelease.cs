// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Storage.LocalStore.Database;

// The files one write may leave without a message.
internal sealed class FileRelease
{
    public HashSet<Guid> Withdrawn { get; } = [];

    public HashSet<Guid> Dropped { get; } = [];

    public bool IsEmpty => this.Withdrawn.Count == 0 && this.Dropped.Count == 0;

    // For a recalled or removed row that is about to be written. A stored row that is already one and names no file has
    // given its files up before, so nothing is looked for again.
    public void Note(ChatMessageItem? stored, ChatMessageItem incoming)
    {
        if (stored is { Attachment: null } and ({ IsRecalled: true } or { RemovedFile: not RemovedFileKind.None }))
        {
            return;
        }

        this.Withdraw(stored);
        this.Withdraw(incoming);
    }

    private void Withdraw(ChatMessageItem? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.Attachment is { ObjectId: var held } && held != Guid.Empty)
        {
            _ = this.Withdrawn.Add(held);
        }

        if (row.RemovedFile != RemovedFileKind.None && row.RemovedFileObjectId != Guid.Empty)
        {
            _ = this.Withdrawn.Add(row.RemovedFileObjectId);
        }
    }

    public ReleasedFiles? Except(IReadOnlySet<Guid> named)
    {
        Guid[] withdrawn = [.. this.Withdrawn.Where(id => !named.Contains(id))];
        Guid[] dropped = [.. this.Dropped.Where(id => !named.Contains(id) && !this.Withdrawn.Contains(id))];
        return withdrawn.Length == 0 && dropped.Length == 0 ? null : new ReleasedFiles(withdrawn, dropped);
    }
}
