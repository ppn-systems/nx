// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Chat.Board;
using Nx.Application.Chat.Messages;
using Nx.Application.Chat.Rooms;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;

namespace Nx.Host.Composition;

/// <summary>Composes the chat persistence stores and the chat collaborator graph.</summary>
internal static class ChatComposition
{
    /// <summary>Creates one PostgreSQL-backed store per chat persistence port.</summary>
    internal static ChatStores CreateStores(NpgsqlDataSource dataSource)
    {
        return new ChatStores
        {
            Rooms = new PostgresRoomStore(dataSource),
            RoomAccess = new PostgresRoomAccessStore(dataSource),
            Timeline = new PostgresRoomTimelineStore(dataSource),
            Labels = new PostgresConversationLabelStore(dataSource),
            Moderation = new PostgresRoomModerationStore(dataSource),
            Administration = new PostgresRoomAdministrationStore(dataSource),
            Preferences = new PostgresRoomPreferenceStore(dataSource),
            Pins = new PostgresMessagePinStore(dataSource),
            Mutations = new PostgresMessageMutationStore(dataSource),
            Reactions = new PostgresMessageReactionStore(dataSource),
            Polls = new PostgresPollStore(dataSource),
            Search = new PostgresMessageSearchStore(dataSource),
            Board = new PostgresRoomBoardStore(dataSource),
            DirectMessagePolicy = new PostgresDirectMessagePolicyStore(dataSource),
            SendPrecheck = new PostgresRoomSendPrecheckStore(dataSource),
            Friendships = new PostgresFriendshipStore(dataSource),
            Invitations = new PostgresRoomInvitationStore(dataSource),
            Oversee = new PostgresRoomOverseeStore(dataSource),
        };
    }

    /// <summary>Creates the <see cref="ChatServices"/> with every collaborator constructed from <paramref name="stores"/>.</summary>
    internal static ChatServices CreateChatServices(
        ChatStores stores,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger logger,
        IStorageObjectStore storageStore,
        IRoomPresenceNotifier presence)
    {
        ArgumentNullException.ThrowIfNull(stores);

        RoomCreationService creation = new(stores.Rooms, memberDirectory, realtime, realtime, time, logger);
        RoomMembershipService membership = new(stores.Rooms, stores.RoomAccess, memberDirectory, realtime, realtime, time);
        ConnectionRoomBinder binder = new(stores.Rooms, realtime);
        RoomMessagingService messaging = new(stores.RoomAccess, stores.Timeline, realtime, time, logger, storageStore, stores.SendPrecheck, presence);
        RoomSyncService sync = new(stores.RoomAccess, stores.Timeline, memberDirectory, realtime, time, stores.Rooms);
        ConversationLabelService labels = new(stores.Labels, memberDirectory, realtime, time);
        RoomModerationService moderation = new(stores.Rooms, stores.RoomAccess, stores.Moderation, realtime, realtime, time, storageStore);
        RoomAdministrationService administration = new(stores.Administration, stores.Rooms, memberDirectory, realtime, realtime, time);
        RoomPreferenceService preferences = new(stores.RoomAccess, stores.Preferences, stores.Pins, stores.Search, memberDirectory, realtime, time);
        RoomBoardService board = new(stores.RoomAccess, stores.Board, stores.SendPrecheck, time);
        RoomInvitationService invitations = new(stores.Invitations, stores.Rooms, stores.RoomAccess, memberDirectory, realtime, realtime, time);
        FriendshipService contacts = new(stores.Friendships, stores.DirectMessagePolicy, stores.Invitations, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(stores.Oversee, memberDirectory, time);
        RoomPresenceService roomPresence = new(stores.Rooms, stores.RoomAccess, presence);
        RoomMessageActionService messageActions = new(stores.RoomAccess, stores.Mutations, realtime, time, logger);
        RoomReactionService reactions = new(stores.RoomAccess, stores.Reactions, realtime, time, logger);
        RoomPollService polls = new(messaging, stores.RoomAccess, stores.Polls, realtime, realtime, time, logger);
        return new ChatServices
        {
            RoomBinder = binder,
            RoomCreation = creation,
            RoomMembership = membership,
            Messaging = messaging,
            Sync = sync,
            Labels = labels,
            Moderation = moderation,
            Administration = administration,
            Preferences = preferences,
            Board = board,
            Contacts = contacts,
            Oversee = oversee,
            Presence = roomPresence,
            MessageActions = messageActions,
            Reactions = reactions,
            Polls = polls,
        };
    }
}
