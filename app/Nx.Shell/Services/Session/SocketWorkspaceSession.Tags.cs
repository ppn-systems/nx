// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
        => _tags.LoadOmnichannelLabelsAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
        => _tags.UpsertOmnichannelLabelAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
        => _tags.DeleteOmnichannelLabelAsync(labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
        => _tags.SetOmnichannelRoomLabelsAsync(roomId, labelIds, ct);
}
