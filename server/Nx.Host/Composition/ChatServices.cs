// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Friends;
using Nx.Abstractions.Chat.Labels;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;

namespace Nx.Host.Composition;

/// <summary>Composition-root parameter object holding the narrow chat collaborators handed to the chat handler classes.</summary>
internal sealed record ChatServices
{
    /// <summary>Gets the connection-to-room binder.</summary>
    public required IConnectionRoomBinder RoomBinder { get; init; }

    /// <summary>Gets the room creation service.</summary>
    public required IRoomCreationService RoomCreation { get; init; }

    /// <summary>Gets the room membership service.</summary>
    public required IRoomMembershipService RoomMembership { get; init; }

    /// <summary>Gets the room messaging service.</summary>
    public required IRoomMessagingService Messaging { get; init; }

    /// <summary>Gets the room sync service.</summary>
    public required IRoomSyncService Sync { get; init; }

    /// <summary>Gets the conversation label service.</summary>
    public required IConversationLabelService Labels { get; init; }

    /// <summary>Gets the room moderation service.</summary>
    public required IRoomModerationService Moderation { get; init; }

    /// <summary>Gets the channel administration service.</summary>
    public required IRoomAdministrationService Administration { get; init; }

    /// <summary>Gets the room preference service.</summary>
    public required IRoomPreferenceService Preferences { get; init; }

    /// <summary>Gets the room board service.</summary>
    public required IRoomBoardService Board { get; init; }

    /// <summary>Gets the friendship service.</summary>
    public required IFriendshipService Friends { get; init; }

    /// <summary>Gets the room oversee service.</summary>
    public required IRoomOverseeService Oversee { get; init; }

    /// <summary>Gets the room presence service.</summary>
    public required IRoomPresenceService Presence { get; init; }

    /// <summary>Gets the room message action service.</summary>
    public required IRoomMessageActionService MessageActions { get; init; }

    /// <summary>Gets the room reaction service.</summary>
    public required IRoomReactionService Reactions { get; init; }

    /// <summary>Gets the room poll service.</summary>
    public required IRoomPollService Polls { get; init; }
}
