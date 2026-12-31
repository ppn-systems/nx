// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Storage.Abstractions;

/// <summary>
/// Segregated workspace session port for the per-scope local cache: disk-only reads (never the network)
/// and local writes for state that only lives on this device (drafts, kept messages, saved attachment paths).
/// </summary>
public interface ILocalCacheWorkspaceSession
{
    /// <summary>Loads the cached rooms from disk.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadCachedRoomsAsync(CancellationToken ct = default);

    /// <summary>Loads the newest cached messages (at most 200) of a room from disk.</summary>
    Task<IReadOnlyList<ChatMessageItem>> LoadCachedMessagesAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads the cached members of a room from disk.</summary>
    Task<IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads the cached personal conversation labels from disk.</summary>
    Task<IReadOnlyList<ConversationLabelItem>> LoadCachedLabelsAsync(CancellationToken ct = default);

    /// <summary>Loads every persisted composer draft keyed by room id.</summary>
    Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default);

    /// <summary>Persists, or removes when <paramref name="draft"/> is <see langword="null"/>, the draft of a room.</summary>
    Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default);

    /// <summary>Loads the messages only this device holds, in their order.</summary>
    Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default);

    /// <summary>Persists a message only this device holds, replacing the one with the same client message id.</summary>
    Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default);

    /// <summary>Forgets a kept message.</summary>
    Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default);

    /// <summary>Loads the persisted local paths of attachments the user saved to disk.</summary>
    Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default);

    /// <summary>Persists the local path of a saved attachment.</summary>
    Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default);
}
