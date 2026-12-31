// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Storage;

/// <summary>What happened to one file.</summary>
public sealed record FileDeletionItem(Guid ObjectId, OpStatus Status);

/// <summary>The answer of a deletion.</summary>
public sealed record FileDeletionOutcome(
    OpStatus Status,
    IReadOnlyList<FileDeletionItem> Items,
    int CopiesDeleted,
    long FreedBytes,
    bool KeptElsewhere)
{
    /// <summary>A refusal with no answers.</summary>
    public static FileDeletionOutcome Refused(OpStatus status) => new(status, [], 0, 0, false);
}

/// <summary>Deletes files of chat messages, behind <c>compliance.file.delete</c> with <c>compliance.file.read</c>.</summary>
public interface IFileDeletionService
{
    /// <summary>Deletes the files, and their forwarded copies when <paramref name="withCopies"/> is set.</summary>
    Task<FileDeletionOutcome> DeleteAsync(
        RequestContext context,
        IReadOnlyList<Guid> objectIds,
        bool withCopies,
        CancellationToken ct = default);
}
