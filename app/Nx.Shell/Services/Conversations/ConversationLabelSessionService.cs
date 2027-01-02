// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Labels;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Conversations;

/// <summary>Loads and edits conversation labels, with a local cache fallback.</summary>
internal sealed class ConversationLabelSessionService(IConversationLabelSocketClient socket, ILocalWorkspaceStore store) : IConversationLabelWorkspaceSession
{
    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <summary>Syncs the labels and replaces the cached copy; falls back to the cache on failure.</summary>
    public async Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        try
        {
            SyncConversationLabelsOutcome outcome = await socket.SyncConversationLabelsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await store.LoadLabelsAsync(ct).ConfigureAwait(false);
            }

            IReadOnlyList<ConversationLabelItem> labels = WorkspaceModelMapper.MapLabels(outcome.Labels);
            await store.ReplaceLabelsAsync(labels, ct).ConfigureAwait(false);
            return labels;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await store.LoadLabelsAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.SendUpsertAsync(labelId, name, colorIndex, sortOrder, roomIds, ct),
            static status => (status, (ConversationLabelItem?)null));

    private async Task<(OpStatus Status, ConversationLabelItem? Label)> SendUpsertAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        Guid[] rawRoomIds = roomIds.Count == 0 ? [] : [.. roomIds];
        UpsertConversationLabelOutcome outcome = await socket
            .UpsertConversationLabelAsync(labelId, name, colorIndex, sortOrder, rawRoomIds, ct)
            .ConfigureAwait(false);

        return (outcome.Status, outcome.Label is null ? null : WorkspaceModelMapper.MapLabel(outcome.Label));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => socket.DeleteConversationLabelAsync(labelId, ct), static status => status);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(Guid roomId, IReadOnlyList<Guid> labelIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        Guid[] rawLabelIds = labelIds.Count == 0 ? [] : [.. labelIds];
        return SocketCallGuard.RefusableAsync(() => socket.SetRoomConversationLabelsAsync(roomId, rawLabelIds, ct), static status => status);
    }

    /// <summary>Raises <see cref="LabelsChanged"/> with the labels another device left.</summary>
    internal void OnPush(IReadOnlyList<ConversationLabelSnapshot> labels)
        => this.LabelsChanged?.Invoke(WorkspaceModelMapper.MapLabels(labels));
}
