// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Services.Session;

/// <summary>
/// The local store as the session's collaborators see it. While customer conversations are withheld it gives none back
/// and takes none in, so that an answer that was under way cannot put one back.
/// </summary>
internal sealed class CustomerStoreGate : ILocalWorkspaceStore
{
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile ILocalWorkspaceStore? _inner;
    private readonly Lock _innerLock = new();
    private bool _isDisposed;
    private readonly string _scopeKey;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<Guid, bool> _rooms = new();
    private volatile bool _withheld;
    private readonly bool _isClosedAtStart;

    public CustomerStoreGate(ILocalWorkspaceStore? local, string scopeKey, TimeProvider time, bool isClosedAtStart = false)
    {
        _isClosedAtStart = isClosedAtStart;
        _scopeKey = scopeKey;
        _time = time;
        if (local is not null)
        {
            _inner = local;
            local.FilesReleased += this.Forward;
        }
    }

    public event Action<ReleasedFiles>? FilesReleased;

    private void Forward(ReleasedFiles files) => this.FilesReleased?.Invoke(files);

    public bool IsWithheld => _withheld;

    /// <summary>Whether one conversation was taken away from the member; set by the owner of the rooms.</summary>
    public Func<Guid, bool> IsTaken { get; set; } = static _ => false;

    public string ScopeKey => _inner?.ScopeKey ?? _scopeKey;

    // A session that starts with its data closed may never be asked anything before it opens.
    private ILocalWorkspaceStore Inner => _inner ?? this.OpenStandIn();

    private ILocalWorkspaceStore OpenStandIn()
    {
        lock (_innerLock)
        {
            if (_inner is null)
            {
                ObjectDisposedException.ThrowIf(_isDisposed, typeof(DiskLocalWorkspaceStore));
                DiskLocalWorkspaceStore standIn = DiskLocalWorkspaceStore.OpenInMemory(_scopeKey, _time);
                standIn.FilesReleased += this.Forward;
                _inner = standIn;
            }

            return _inner;
        }
    }

    /// <summary>
    /// Puts the store of the account in place of the empty one a session starts with while its data is closed. What that
    /// one was given is dropped: no cursor of the real store moved for it.
    /// </summary>
    public void Open(ILocalWorkspaceStore store)
    {
        lock (_innerLock)
        {
            // A replaced stand-in is not disposed: a call that already holds it may still run. The collector frees it.
            _inner?.FilesReleased -= this.Forward;

            store.FilesReleased += this.Forward;
            _inner = store;
        }

        _ = _opened.TrySetResult();
    }

    /// <summary>Ends the waiting for a store that will not come.</summary>
    public void GiveUp() => _ = _opened.TrySetResult();

    public void Withhold(IEnumerable<Guid> roomIds)
    {
        this.Note(roomIds);
        _withheld = true;
    }

    public void Restore()
    {
        _withheld = false;
        _rooms.Clear();
    }

    /// <summary>Removes every stored customer conversation; its draft text stays, without the quoted message.</summary>
    /// <returns>False when something could not be removed, so that it is worth trying again.</returns>
    public async Task<bool> PurgeAsync()
    {
        try
        {
            IReadOnlyList<ConversationRoomItem> stored = await this.Inner.LoadRoomsAsync().ConfigureAwait(false);
            this.Note(stored.Where(static r => r.Section == WorkspaceSection.Omnichannel).Select(static r => r.RoomId));
            IReadOnlyDictionary<Guid, RoomDraftState> drafts = await this.Inner.LoadDraftsAsync().ConfigureAwait(false);
            bool complete = true;
            foreach (Guid roomId in _rooms.Keys)
            {
                if (!_withheld)
                {
                    return true;
                }

                complete &= await this.RemoveAsync(roomId, drafts.GetValueOrDefault(roomId)).ConfigureAwait(false);
            }

            return complete;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // What stays on disk is not given back while the right is withheld.
            return false;
        }
    }

    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
        => this.Allowed(await this.Inner.LoadRoomsAsync(ct).ConfigureAwait(false));

    public IRoomListReplacement BeginRoomListReplacement() => new Replacement(this.Inner.BeginRoomListReplacement(), this);

    public Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default)
        => this.Inner.SetStrangerFlagsAsync(friendMemberIds, ct);

    /// <summary>Told when the row of a room was written, so that nothing older stands in for it.</summary>
    public Action<Guid> RoomRowWritten { get; set; } = static _ => { };

    public async Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (this.IsTaken(room.RoomId) || (_withheld && room.Section == WorkspaceSection.Omnichannel))
        {
            return;
        }

        await this.Inner.UpsertRoomAsync(room, ct).ConfigureAwait(false);
        this.RoomRowWritten(room.RoomId);
    }

    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default) => this.Inner.RemoveRoomAsync(roomId, ct);

    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.FromResult<IReadOnlyList<ChatMessageItem>>([]) : this.Inner.LoadMessagesAsync(roomId, limit, ct);

    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default) => this.Inner.GetHighestRoomSeqAsync(roomId, ct);

    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default) => this.Inner.DeleteMessageAsync(roomId, messageId, ct);

    public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default) => this.Inner.ClearRoomMessagesAsync(roomId, upToRoomSeq, ct);

    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.CompletedTask : this.Inner.UpsertMessagesAsync(roomId, messages, ct);

    public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default) => this.Inner.UpdatePollAsync(roomId, messageId, poll, ct);

    public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.CompletedTask : this.Inner.UpdateChannelPollAsync(roomId, messageId, poll, ct);

    public Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.CompletedTask : this.Inner.UpdateFriendInviteAsync(roomId, messageId, invite, ct);

    public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.FromResult(false) : this.Inner.UpsertPushedMessageAsync(roomId, message, ct);

    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
        => this.Inner.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, removals, ct);

    public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default) => this.Inner.GetRoomSeqsAsync(roomId, ct);

    public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default)
        => this.Holds(roomId) ? Task.CompletedTask : this.Inner.ApplyConversationSyncAsync(roomId, messages, cursor, replaceRoomMessages, ct);

    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default) => this.Inner.GetHighestModSeqAsync(roomId, ct);

    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default) => this.Inner.LoadMembersAsync(roomId, ct);

    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default) => this.Inner.ReplaceMembersAsync(roomId, members, ct);

    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default) => this.Inner.LoadLabelsAsync(ct);

    // Asked once per session and kept: an empty answer from before the store is open would lose the stored names.
    public async Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default)
    {
        if (_isClosedAtStart)
        {
            await _opened.Task.WaitAsync(ct).ConfigureAwait(false);
        }

        return await this.Inner.LoadMemberNamesAsync(ct).ConfigureAwait(false);
    }

    public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default) => this.Inner.SaveMemberNamesAsync(names, ct);

    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default) => this.Inner.ReplaceLabelsAsync(labels, ct);

    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default) => this.Inner.LoadDraftsAsync(ct);

    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
        => this.Inner.SaveDraftAsync(roomId, draft is not null && _withheld && _rooms.ContainsKey(roomId) ? draft with { QuoteReply = null } : draft, ct);

    public async Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
    {
        IReadOnlyList<KeptMessage> kept = await this.Inner.LoadKeptMessagesAsync(ct).ConfigureAwait(false);
        return [.. kept.Where(k => !this.Holds(k.Message.RoomId))];
    }

    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
        => this.Holds(kept.Message.RoomId) ? Task.CompletedTask : this.Inner.SaveKeptMessageAsync(kept, ct);

    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default) => this.Inner.RemoveKeptMessageAsync(roomId, clientMessageId, ct);

    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default) => this.Inner.LoadSavedAttachmentPathsAsync(ct);

    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default) => this.Inner.SetSavedAttachmentPathAsync(messageId, localPath, ct);

    public ValueTask DisposeAsync()
    {
        ILocalWorkspaceStore? inner;
        lock (_innerLock)
        {
            _isDisposed = true;
            inner = _inner;
        }

        return inner?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private bool Holds(Guid roomId) => this.IsTaken(roomId) || (_withheld && _rooms.ContainsKey(roomId));

    private void Note(IEnumerable<Guid> roomIds)
    {
        foreach (Guid roomId in roomIds)
        {
            _rooms[roomId] = true;
        }
    }

    private IReadOnlyList<ConversationRoomItem> Allowed(IReadOnlyList<ConversationRoomItem> rooms)
        => [.. rooms.Where(r => !this.IsTaken(r.RoomId) && (!_withheld || r.Section != WorkspaceSection.Omnichannel))];

    private async Task<bool> RemoveAsync(Guid roomId, RoomDraftState? draft)
    {
        try
        {
            await this.Inner.RemoveRoomAsync(roomId).ConfigureAwait(false);
            if (draft is not null)
            {
                await this.Inner.SaveDraftAsync(roomId, draft with { QuoteReply = null }).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The others are still removed.
            return false;
        }
    }

    private sealed class Replacement(IRoomListReplacement replacement, CustomerStoreGate gate) : IRoomListReplacement
    {
        public Task ReplaceAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
            => replacement.ReplaceAsync(gate.Allowed(rooms), ct);

        public void Dispose() => replacement.Dispose();
    }
}
