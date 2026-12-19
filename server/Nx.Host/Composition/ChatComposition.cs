// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Chat;
using Nx.Infrastructure.Persistence.Chat;

namespace Nx.Host.Composition;

/// <summary>Composes the chat persistence stores and the <see cref="ChatRoomService"/> collaborator graph.</summary>
internal static class ChatComposition
{
    /// <summary>Creates one PostgreSQL-backed store per chat persistence port.</summary>
    internal static ChatStores CreateStores(NpgsqlDataSource dataSource)
    {
        return new ChatStores
        {
            Rooms = new PostgresRoomStore(dataSource),
            Timeline = new PostgresRoomTimelineStore(dataSource),
            Labels = new PostgresConversationLabelStore(dataSource),
            Moderation = new PostgresRoomModerationStore(dataSource),
            Preferences = new PostgresRoomPreferenceStore(dataSource),
            Pins = new PostgresMessagePinStore(dataSource),
            Mutations = new PostgresMessageMutationStore(dataSource),
            Reactions = new PostgresMessageReactionStore(dataSource),
            Search = new PostgresMessageSearchStore(dataSource),
            Board = new PostgresRoomBoardStore(dataSource),
            DirectMessagePolicy = new PostgresDirectMessagePolicyStore(dataSource),
            SendPrecheck = new PostgresRoomSendPrecheckStore(dataSource),
            Friendships = new PostgresFriendshipStore(dataSource),
            Invitations = new PostgresRoomInvitationStore(dataSource),
            Oversee = new PostgresRoomOverseeStore(dataSource),
        };
    }

    /// <summary>Creates a <see cref="ChatRoomService"/> with every collaborator constructed from <paramref name="stores"/>.</summary>
    internal static ChatRoomService CreateChatRoomService(
        ChatStores stores,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger<ChatRoomService> logger,
        IStorageObjectStore? storageStore = null,
        IOrganizationStore? organizations = null,
        IRoomPresenceNotifier? presence = null)
    {
        ArgumentNullException.ThrowIfNull(stores);

        RoomLifecycleService lifecycle = new(stores.Rooms, memberDirectory, realtime, realtime, time, logger, stores.Preferences);
        IOrganizationStore? organizationStore = organizations ?? memberDirectory as IOrganizationStore;
        IRoomPresenceNotifier? presenceNotifier = presence ?? realtime as IRoomPresenceNotifier;
        RoomMessagingService messaging = new(stores.Rooms, stores.Timeline, memberDirectory, realtime, time, logger, storageStore, stores.SendPrecheck, organizationStore, presenceNotifier);
        RoomSyncService sync = new(stores.Rooms, stores.Timeline, memberDirectory, realtime, time);
        ConversationLabelService labels = new(stores.Labels, memberDirectory, realtime, time);
        RoomModerationService moderation = new(stores.Rooms, stores.Moderation, memberDirectory, realtime, realtime, time, storageStore);
        RoomPreferenceService preferences = new(stores.Rooms, stores.Preferences, stores.Pins, stores.Search, memberDirectory, realtime, time);
        RoomBoardService board = new(stores.Rooms, stores.Board, memberDirectory, time);
        RoomInvitationService invitations = new(stores.Invitations, stores.Rooms, memberDirectory, realtime, realtime, time, stores.Preferences);
        ContactRelationshipService contacts = new(stores.Friendships, stores.DirectMessagePolicy, stores.Invitations, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(stores.Oversee, memberDirectory, time);
        RoomPresenceService roomPresence = new(stores.Rooms, memberDirectory, organizationStore, presenceNotifier);
        RoomMessageActionService messageActions = new(stores.Rooms, stores.Mutations, memberDirectory, realtime, time, logger);
        RoomReactionService reactions = new(stores.Rooms, stores.Reactions, memberDirectory, realtime, time, logger);
        return new ChatRoomService(lifecycle, lifecycle, messaging, sync, labels, moderation, preferences, board, contacts, oversee, roomPresence, messageActions, reactions);
    }
}
