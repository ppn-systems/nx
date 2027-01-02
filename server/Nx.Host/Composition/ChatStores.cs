// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Friends;
using Nx.Abstractions.Persistence.Chat.Labels;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;

namespace Nx.Host.Composition;

/// <summary>Bundle of the segregated chat persistence ports backed by one PostgreSQL data source.</summary>
internal sealed record ChatStores
{
    /// <summary>Gets the room and membership store.</summary>
    public required IRoomStore Rooms { get; init; }

    /// <summary>Gets the narrow room-access port used by the shared room access guard; defaults to <see cref="Rooms"/> when it also implements the port.</summary>
    public IRoomAccessStore RoomAccess
    {
        get => _roomAccess ?? this.Rooms as IRoomAccessStore ?? throw new InvalidOperationException("The room store does not implement IRoomAccessStore.");
        init => _roomAccess = value;
    }

    private readonly IRoomAccessStore? _roomAccess;

    /// <summary>Gets the message timeline store.</summary>
    public required IRoomTimelineStore Timeline { get; init; }

    /// <summary>Gets the conversation label store.</summary>
    public required IConversationLabelStore Labels { get; init; }

    /// <summary>Gets the room moderation store.</summary>
    public required IRoomModerationStore Moderation { get; init; }

    /// <summary>Gets the channel administration store.</summary>
    public required IRoomAdministrationStore Administration { get; init; }

    /// <summary>Gets the room preference store.</summary>
    public required IRoomPreferenceStore Preferences { get; init; }

    /// <summary>Gets the message pin store.</summary>
    public required IMessagePinStore Pins { get; init; }

    /// <summary>Gets the message edit/recall store.</summary>
    public required IMessageMutationStore Mutations { get; init; }

    /// <summary>Gets the message reaction store.</summary>
    public required IMessageReactionStore Reactions { get; init; }

    /// <summary>Gets the poll store; defaults to <see cref="Timeline"/> when it also implements the port, as a poll is written by the append.</summary>
    public IPollStore Polls
    {
        get => _polls ?? this.Timeline as IPollStore ?? throw new InvalidOperationException("The timeline store does not implement IPollStore.");
        init => _polls = value;
    }

    private readonly IPollStore? _polls;

    /// <summary>Gets the message search store.</summary>
    public required IMessageSearchStore Search { get; init; }

    /// <summary>Gets the room board store.</summary>
    public required IRoomBoardStore Board { get; init; }

    /// <summary>Gets the direct-message policy store.</summary>
    public required IDirectMessagePolicyStore DirectMessagePolicy { get; init; }

    /// <summary>Gets the batched pre-send read store.</summary>
    public required IRoomSendPrecheckStore SendPrecheck { get; init; }

    /// <summary>Gets the friendship store.</summary>
    public required IFriendshipStore Friendships { get; init; }

    /// <summary>Gets the room invitation store.</summary>
    public required IRoomInvitationStore Invitations { get; init; }

    /// <summary>Gets the audited read-only oversee store.</summary>
    public required IRoomOverseeStore Oversee { get; init; }
}
