// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.SignIn;

namespace Nx.UI.Core.Messages.Abstractions;

/// <summary>
/// Segregated workspace session port for internal chat rooms, messages, reactions, typing, and read cursors.
/// </summary>
public interface IChatWorkspaceSession : IAsyncDisposable
{
    /// <summary>Signed-in account and server scope descriptor.</summary>
    ServerAccountDescriptor Account { get; }

    /// <summary>Raised when a new message or timeline change arrives from the server.</summary>
    event Action<ChatMessageItem>? MessageReceived;

    /// <summary>Raised when the room list or read state changes from another device.</summary>
    event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <summary>
    /// Whether the server has said what kind of room this is, so that a send takes the right route. A room list
    /// read from disk does not say it.
    /// </summary>
    bool IsRoomKindKnown(Guid roomId);

    /// <summary>Loads authoritative room summaries for this scope.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default);

    /// <summary>
    /// True when the last <see cref="LoadRoomsAsync"/> got no answer from the server, so that what it returned is only
    /// what this device had stored.
    /// </summary>
    bool LastRoomListLoadFailed { get; }

    /// <summary>Loads messages for <paramref name="roomId"/>.</summary>
    Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// True when the latest <see cref="LoadMessagesAsync"/> of the room did not reach the server, so that what it
    /// returned is only what was held and says nothing about which messages are gone.
    /// </summary>
    bool LastMessageLoadFailed(Guid roomId);

    /// <summary>
    /// The rows the latest <see cref="LoadMessagesAsync"/> of a room reported as changed, those below the
    /// newest page included. <see langword="null"/> when what changed further back is not known: the server answered
    /// with the newest page only, or the room is a channel conversation.
    /// </summary>
    IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId);

    /// <summary>Loads room members / directory entries for mentions and details drawer.</summary>
    Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Sends a message, inline quote-reply, or omnichannel internal note.</summary>
    /// <param name="roomId">Target room.</param>
    /// <param name="clientMessageId">Client-generated id used to dedupe retries.</param>
    /// <param name="body">Message text.</param>
    /// <param name="quoteReply">Inline quote-reply preview, if any.</param>
    /// <param name="isInternalNote">True for an omnichannel internal note.</param>
    /// <param name="mentionIds">Internal-chat member ids mentioned in <paramref name="body"/>.</param>
    /// <param name="mentionAll">True when the internal-chat message mentions everyone.</param>
    /// <param name="channelMentions">Outbound @mention spans over <paramref name="body"/> for omnichannel conversations; empty for internal rooms and notes.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        IReadOnlyList<ChannelMentionWire> channelMentions,
        CancellationToken ct = default);

    /// <summary>
    /// Toggles an emoji reaction on a message. The reactions are the new ones on <see cref="OpStatus.Ok"/>; a refusal is
    /// its status, and a call that got no answer throws.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default);

    /// <summary>Advances the read cursor for <paramref name="roomId"/>; the cursor moved only on <see cref="OpStatus.Ok"/>.</summary>
    Task<OpStatus> MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

    /// <summary>Other members' typing and read positions (ephemeral presence).</summary>
    IRoomPresenceSource Presence { get; }

    /// <summary>Notifies the room whether the local user is currently typing.</summary>
    Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default);

    /// <summary>Creates a new internal chat group or channel.</summary>
    Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// Returns one page of the public groups whose name holds <paramref name="query"/>, ignoring accents; an empty cursor
    /// asks for the first page. A refusal is its status, and a call that got no answer throws.
    /// </summary>
    Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default);

    /// <summary>Joins a public group. A refusal is its status, and a call that got no answer throws.</summary>
    Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Returns one page of active colleagues whose name or email matches <paramref name="query"/>, ignoring case and
    /// accents; an empty query matches everyone, and no cursor asks for the first page.
    /// </summary>
    Task<MemberSearchPage> SearchOrganizationMembersAsync(
        string query,
        MemberSearchCursor? after = null,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the names of <paramref name="memberIds"/>, asking the server for the ones not known yet. A member that
    /// could not be named is absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default);

    /// <summary>Opens or lazily creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default);
}
