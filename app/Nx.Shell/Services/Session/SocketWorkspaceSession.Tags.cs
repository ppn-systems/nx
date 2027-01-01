// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelTagsAsync(CancellationToken ct = default)
        => _tags.LoadOmnichannelTagsAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelTagAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
        => _tags.UpsertOmnichannelTagAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmnichannelTagAsync(Guid labelId, CancellationToken ct = default)
        => _tags.DeleteOmnichannelTagAsync(labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelRoomTagsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
        => _tags.SetOmnichannelRoomTagsAsync(roomId, labelIds, ct);
}
