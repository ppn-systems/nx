// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Conversations.Labels;

/// <summary>
/// Adapts the tag methods on <see cref="IOmnichannelWorkspaceSession"/>
/// to <see cref="IConversationLabelWorkspaceSession"/> for unified label management.
/// </summary>
internal sealed class OmnichannelTagSessionAdapter : IConversationLabelWorkspaceSession
{
    private readonly IOmnichannelWorkspaceSession _session;

    public OmnichannelTagSessionAdapter(IOmnichannelWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged
    {
        add => _session.OmnichannelTagsChanged += value;
        remove => _session.OmnichannelTagsChanged -= value;
    }

    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
        => _session.LoadOmnichannelTagsAsync(ct);

    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
        => _session.UpsertOmnichannelTagAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
        => _session.DeleteOmnichannelTagAsync(labelId, ct);

    public Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
        => _session.SetOmnichannelRoomTagsAsync(roomId, labelIds, ct);
}
