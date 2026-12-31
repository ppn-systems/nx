// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;

namespace Nx.Socket.Abstractions;

/// <summary>The files the organization keeps, for whoever may see them. The server audits every call.</summary>
public interface IFileLibrarySocketClient
{
    /// <summary>Reads one page.</summary>
    Task<LibraryPageSnapshot> ListAsync(LibraryQuery query, CancellationToken ct = default);

    /// <summary>Reads the figures.</summary>
    Task<LibraryFiguresSnapshot> GetFiguresAsync(CancellationToken ct = default);

    /// <summary>Asks for links; opening and downloading take one file.</summary>
    Task<LibraryLinksSnapshot> GetLinksAsync(
        IReadOnlyList<Guid> objectIds,
        LibraryLinkIntent intent,
        CancellationToken ct = default);

    /// <summary>Deletes files of chat messages, and their forwarded copies when asked.</summary>
    Task<LibraryDeletionSnapshot> DeleteAsync(
        IReadOnlyList<Guid> objectIds,
        bool withCopies,
        CancellationToken ct = default);
}
