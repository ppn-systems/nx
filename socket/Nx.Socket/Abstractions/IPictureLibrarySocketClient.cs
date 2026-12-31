// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;

namespace Nx.Socket.Abstractions;

/// <summary>The pictures members sent, for whoever may see them. The server audits every call.</summary>
public interface IPictureLibrarySocketClient
{
    /// <summary>Reads one page.</summary>
    Task<PicturePageSnapshot> ListAsync(PictureQuery query, CancellationToken ct = default);

    /// <summary>Reads the figures.</summary>
    Task<PictureFiguresSnapshot> GetFiguresAsync(CancellationToken ct = default);

    /// <summary>Asks for links; opening and downloading take one message.</summary>
    Task<PictureLinksSnapshot> GetLinksAsync(
        IReadOnlyList<Guid> messageIds,
        PictureLinkIntent intent,
        CancellationToken ct = default);
}
