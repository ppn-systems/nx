// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Client.Sessions;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Shell.Push;
using Nx.Shell.Services.Abstractions;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Services;

/// <summary>
/// Live <see cref="IWorkspaceSession"/> wrapping a key-pinned <see cref="ISocketSession"/> over Nalix WebSocket.
/// </summary>
public sealed partial class SocketWorkspaceSession : IWorkspaceSession, IPushRegistrationWorkspaceSession, IWorkspaceSessionState, IRateLimitWorkspaceSession
{
    private const int CachedMessageLimit = 200;

    private readonly ISocketSession _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly QuickReplySessionService _quickReplies;
    private readonly ContactSessionService _contacts;
    private readonly ProfileSessionService _profile;
    private readonly RoomManagementSessionService _roomManagement;
    private readonly ILocalWorkspaceStore _store;
    private readonly IDisposable _timelineSub;
    private readonly IDisposable _listSub;
    private readonly RoomListPushService _roomList;
    private readonly IDisposable _labelsSub;
    private readonly IDisposable _contactsSub;
    private readonly IDisposable _channelMessagesSub;
    private readonly IDisposable _channelConversationsSub;
    private readonly IDisposable _channelTagsSub;
    private readonly IDisposable _channelQuickRepliesSub;
    private readonly IDisposable _channelContactSub;
    private readonly IDisposable _permissionsSub;
    private readonly IDisposable _channelAccountsSub;
    private readonly ChannelRoomStore _channelRoomStore;
    private readonly TagSessionService _tags;
    private readonly ChannelContactSessionService _channelContacts;
    private readonly ReactionSessionService _reactions;
    private readonly ChannelAccountRegistry _channelAccounts;
    private readonly MemberDirectoryService _memberDirectory;
    private readonly PushRegistrationCoordinator? _push;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SocketWorkspaceSession"/>.</summary>
    public SocketWorkspaceSession(
        ServerAccountDescriptor account,
        ISocketSession socket,
        LocalizationService? localization = null,
        TimeProvider? time = null,
        SidecarStorageHttpClient? storageClient = null,
        ILocalWorkspaceStore? localStore = null,
        SessionLifecycle? lifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(socket);

        this.Account = account;
        _socket = socket;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
        _store = localStore ?? new InMemoryLocalWorkspaceStore(account.ScopeKey, _time);
        _objectTransfer = new WorkspaceObjectTransferService(socket, storageClient ?? new SidecarStorageHttpClient(account.ScopeKey));
        _quickReplies = new QuickReplySessionService(socket, this);
        _contacts = new ContactSessionService(socket);
        _profile = new ProfileSessionService(socket, _objectTransfer, this);
        _channelRoomStore = new ChannelRoomStore(_store);
        _roomManagement = new RoomManagementSessionService(socket, _objectTransfer, _loc, _time, this, _channelRoomStore, _store);
        _tags = new TagSessionService(socket, this, _channelRoomStore);
        _channelContacts = new ChannelContactSessionService(socket, this, _channelRoomStore);
        _reactions = new ReactionSessionService(new ChannelReactionSessionService(socket, _channelRoomStore, _store, CachedMessageLimit), new ChatReactionSessionService(socket, _store, CachedMessageLimit), _channelRoomStore);
        _channelAccounts = new ChannelAccountRegistry(socket, this, _channelRoomStore);
        _memberDirectory = new MemberDirectoryService(socket, this);
        _messageActions = new MessageActionSessionService(socket);

        _timelineSub = _socket.SubscribeRoomTimeline(this.OnTimelinePush);
        _roomList = new RoomListPushService(socket, _loc, _time, (id, seq, mentions) => this.RoomReadStateUpdated?.Invoke(id, seq, mentions));
        _listSub = _socket.SubscribeRoomListChanges(_roomList.OnPush);
        _labelsSub = _socket.SubscribeConversationLabelsChanged(this.OnLabelsPush);
        _contactsSub = _socket.SubscribeContactsChanged(_contacts.OnPush);
        _channelMessagesSub = _socket.SubscribeChannelMessages(this.OnChannelMessagePush);
        _channelConversationsSub = _socket.SubscribeConversationChanges(this.OnConversationPush);
        _channelAccountsSub = _socket.SubscribeChannelAccountStatusChanges(_channelAccounts.OnPush);
        _channelTagsSub = _socket.SubscribeTagsChanged(_tags.OnPush);
        _channelQuickRepliesSub = _socket.SubscribeQuickRepliesChanged(_quickReplies.OnChangedHint);
        _channelContactSub = _socket.SubscribeChannelContactChanged(_channelContacts.OnPush);
        _permissionsSub = _socket.SubscribeMemberPermissionsChanged(this.OnMemberPermissionsPush);
        this.Presence = new RoomPresenceBridge(socket, account.MemberId);
        _channelPermissions = OmnichannelPermissionSet.Create(account.EffectivePermissions);

        // Push registration starts only now, after authentication; it never blocks and never throws into the UI.
        if (PushRegistrationHost.IsActive && socket is SocketSession liveSocket)
        {
            _push = new PushRegistrationCoordinator(
                PushRegistrationHost.TokenSource,
                new PushDeviceSocketClient(liveSocket),
                PushRegistrationHost.DeviceIds,
                account.ScopeKey, PushRegistrationHost.AppId,
                _loc.ActiveCulture.Name, _time);
            _push.Start();
        }

        this.AttachLifecycle(lifecycle);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; private set; }

    /// <inheritdoc />
    public IRoomPresenceSource Presence { get; }

    ServerAccountDescriptor IWorkspaceSessionState.Account
    {
        get => this.Account;
        set => this.Account = value;
    }

    OmnichannelPermissionSet IWorkspaceSessionState.OmnichannelPermissions => this.OmnichannelPermissions;

    bool IWorkspaceSessionState.IsDisposed => _disposed;

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
    {
        add => _roomList.PreferencesChanged += value;
        remove => _roomList.PreferencesChanged -= value;
    }

    /// <inheritdoc />
    public event Action? RateLimited
    {
        add => RateLimitRelay.Add(_socket, value);
        remove => RateLimitRelay.Remove(_socket, value);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        try
        {
            SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await this.LoadRoomsFallbackAsync(ct).ConfigureAwait(false);
            }

            DateTimeOffset nowUtc = _time.GetUtcNow();
            List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
            for (int i = 0; i < outcome.Rooms.Count; i++)
            {
                rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], _loc, nowUtc));
            }

            await this.AppendOmnichannelRoomsAsync(rooms, ct).ConfigureAwait(false);

            // One merged replace: ReplaceRoomsAsync deletes every cached room missing from the list.
            await _store.ReplaceRoomsAsync(rooms, ct).ConfigureAwait(false);
            return rooms;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadRoomsFallbackAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsFallbackAsync(CancellationToken ct)
    {
        IReadOnlyList<ConversationRoomItem> cached = await this.LoadCachedRoomsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                _channelRoomStore[cached[i].RoomId] = cached[i];
            }
        }

        return cached;
    }

    /// <inheritdoc />
    public Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => _socket.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
    {
        if (_channelRoomStore.Contains(roomId) || this.Oversee.Contains(roomId))
        {
            return await this.LoadRoutedMessagesAsync(roomId, ct).ConfigureAwait(false);
        }

        try
        {
            long since = await _store.GetHighestModSeqAsync(roomId, ct).ConfigureAwait(false);
            SyncRoomOutcome outcome = await _socket
                .SyncRoomAsync(roomId, sinceModSeq: since, limit: CachedMessageLimit, ct: ct)
                .ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await this.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(false);
            }

            List<StoredMessage> stored = new(outcome.Messages.Count);
            long maxModSeq = 0;
            for (int i = 0; i < outcome.Messages.Count; i++)
            {
                ChatMessageSnapshot snapshot = outcome.Messages[i];
                stored.Add(WorkspaceModelMapper.MapStoredMessage(
                    snapshot,
                    this.Account.MemberId,
                    this.Account.DisplayName,
                    _loc));
                if (snapshot.ModSeq > maxModSeq)
                {
                    maxModSeq = snapshot.ModSeq;
                }
            }

            if (outcome.HasMore)
            {
                // More changes than one page: the server returned the newest page, so the local copy is replaced.
                await _store.ReplaceRoomMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
            }
            else if (stored.Count > 0)
            {
                await _store.UpsertMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
            }

            if (stored.Count > 0)
            {
                // Cursor = max mod_seq actually received, never HeadSeq (hidden/expired rows would skip a gap).
                await _store.SetHighestModSeqAsync(roomId, maxModSeq, ct).ConfigureAwait(false);
            }

            return await _store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        if (this.Oversee.Contains(roomId)) { return []; }
        try
        {
            (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await _socket
                .ListRoomMembersAsync(roomId, ct)
                .ConfigureAwait(false);

            if (status != OpStatus.Ok)
            {
                return await this.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(false);
            }

            List<ConversationMemberItem> result = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                result.Add(WorkspaceModelMapper.MapRoomMember(members[i], _loc));
            }

            await _store.ReplaceMembersAsync(roomId, result, ct).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds, bool mentionAll = false,
        CancellationToken ct = default)
    {
        if (_channelRoomStore.Contains(roomId))
        {
            return await this.SendOmnichannelMessageAsync(roomId, clientMessageId, body, quoteReply, isInternalNote, ct)
                .ConfigureAwait(false);
        }

        if (isInternalNote)
        {
            throw new NotSupportedException("Omnichannel internal notes are not supported over the internal chat socket session.");
        }
        ArgumentNullException.ThrowIfNull(mentionIds);
        Guid[] mentions = mentionIds.Count == 0 ? [] : [.. mentionIds];

        SendMessageOutcome outcome = await _socket.SendMessageAsync(
            roomId,
            clientMessageId,
            body,
            quoteReply?.TargetMessageId,
            mentions,
            mentionAll: mentionAll,
            ct: ct).ConfigureAwait(false);

        ChatMessageItem sent = new()
        {
            MessageId = outcome.IsOk ? outcome.MessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = outcome.RoomSeq,
            ClientMessageId = clientMessageId,
            SenderId = this.Account.MemberId,
            SenderName = this.Account.DisplayName,
            IsMine = true,
            Body = body,
            MentionedMemberIds = mentions,
            MentionAll = mentionAll,
            QuoteReply = quoteReply,
            DeliveryState = outcome.IsOk ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = outcome.CreatedAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(outcome.CreatedAtUnixMs)
                : _time.GetUtcNow(),
        };

        if (outcome.IsOk)
        {
            try
            {
                // ModSeq 0: the next delta sync replaces this row; highest_mod_seq is untouched.
                await _store.UpsertMessagesAsync(roomId, [new StoredMessage(sent, 0, 0)], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The cache is best-effort; a failed write never fails the send.
            }
        }

        return sent;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReactionSummaryItem>> ToggleReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)
        => _reactions.ToggleAsync(roomId, messageId, emoji, ct);

    /// <inheritdoc />
    public async Task MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        if (_channelRoomStore.Contains(roomId))
        {
            await this.MarkOmnichannelReadAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
            return;
        }

        _ = await _socket.MarkRoomReadAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
        => this.Presence.SendTypingAsync(roomId, isTyping, ct);

    /// <inheritdoc />
    public async Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default)
    {
        RoomKind kind = isPrivate ? RoomKind.PrivateChannel : RoomKind.PublicChannel;
        Guid[]? initialIds = initialMemberIds is { Count: > 0 } ? [.. initialMemberIds] : null;
        OpenRoomOutcome outcome = await _socket.CreateChannelAsync(kind, name, topic, initialMemberIds: initialIds, ct: ct).ConfigureAwait(false);

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            MemberCount = 1 + (initialIds?.Length ?? 0),
            MyRole = RoomMemberRole.Owner,
            LastSeq = outcome.LastSeq,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadOrganizationDirectoryAsync(CancellationToken ct = default)
        => _memberDirectory.LoadOrganizationDirectoryAsync(ct);

    /// <inheritdoc />
    public async Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        OpenRoomOutcome outcome = await _socket.OpenDirectRoomAsync(peerMemberId, ct).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.RoomId == Guid.Empty)
        {
            return null;
        }

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            ExternalChannel = ExternalChannelKind.None,
            PeerMemberId = peerMemberId,
            Title = _loc.Format("FallbackMemberNameFormat", peerMemberId.ToString("N")[..6]),
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            LastSeq = outcome.LastSeq,
            MemberCount = 2,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        try
        {
            SyncConversationLabelsOutcome outcome = await _socket.SyncConversationLabelsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await this.LoadCachedLabelsAsync(ct).ConfigureAwait(false);
            }

            IReadOnlyList<ConversationLabelItem> labels = WorkspaceModelMapper.MapLabels(outcome.Labels);
            await _store.ReplaceLabelsAsync(labels, ct).ConfigureAwait(false);
            return labels;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadCachedLabelsAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        Guid[] rawRoomIds = roomIds.Count == 0 ? [] : [.. roomIds];
        UpsertConversationLabelOutcome outcome = await _socket
            .UpsertConversationLabelAsync(labelId, name, colorIndex, sortOrder, rawRoomIds, ct)
            .ConfigureAwait(false);

        return (outcome.Status, outcome.Label is null ? null : WorkspaceModelMapper.MapLabel(outcome.Label));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
        => _socket.DeleteConversationLabelAsync(labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        Guid[] rawLabelIds = labelIds.Count == 0 ? [] : [.. labelIds];
        return _socket.SetRoomConversationLabelsAsync(roomId, rawLabelIds, ct);
    }

    /// <inheritdoc />
    public Task UnregisterPushAsync(CancellationToken ct = default)
        => _push is null ? Task.CompletedTask : _push.SignOutAsync(ct);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timelineSub.Dispose();
        _listSub.Dispose();
        _roomList.Dispose();
        _labelsSub.Dispose();
        _contactsSub.Dispose();
        _channelMessagesSub.Dispose();
        _channelConversationsSub.Dispose();
        _channelAccountsSub.Dispose();
        _channelTagsSub.Dispose();
        _channelQuickRepliesSub.Dispose();
        _channelContactSub.Dispose();
        _permissionsSub.Dispose();
        this.Presence.Dispose();
        _objectTransfer.Dispose();
        if (_push is not null)
        {
            await _push.DisposeAsync().ConfigureAwait(false);
        }

        await this.DetachLifecycleAsync().ConfigureAwait(false);
        await _socket.DisposeAsync().ConfigureAwait(false);

        Task pending;
        lock (_persistLock)
        {
            pending = _persistTail;
        }

        await pending.ConfigureAwait(false);

        // Closes the connection only; the workspace.db file is kept across sign-out.
        await _store.DisposeAsync().ConfigureAwait(false);
    }

    private void OnLabelsPush(IReadOnlyList<ConversationLabelSnapshot> labels)
        => this.LabelsChanged?.Invoke(WorkspaceModelMapper.MapLabels(labels));

    private void OnTimelinePush(ChatTimelinePush push)
    {
        StoredMessage stored = WorkspaceModelMapper.MapStoredMessage(
            push.Message,
            this.Account.MemberId,
            this.Account.DisplayName,
            _loc);
        _ = this.PersistPushAsync(stored);
        this.MessageReceived?.Invoke(stored.Message);
    }
}
