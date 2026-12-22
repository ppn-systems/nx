// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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

    /// <summary>Creates the <see cref="ChatServices"/> with every collaborator constructed from <paramref name="stores"/>.</summary>
    internal static ChatServices CreateChatServices(
        ChatStores stores,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger logger,
        IStorageObjectStore? storageStore = null,
        IOrganizationStore? organizations = null,
        IRoomPresenceNotifier? presence = null,
        ChatReceiptsSettingCache? receiptsCache = null)
    {
        ArgumentNullException.ThrowIfNull(stores);

        RoomCreationService creation = new(stores.Rooms, memberDirectory, realtime, realtime, time, logger);
        RoomMembershipService membership = new(stores.Rooms, stores.RoomAccess, memberDirectory, realtime, realtime, time, stores.Preferences);
        ConnectionRoomBinder binder = new(stores.Rooms, memberDirectory, realtime);
        IOrganizationStore? organizationStore = organizations ?? memberDirectory as IOrganizationStore;
        IRoomPresenceNotifier? presenceNotifier = presence ?? realtime as IRoomPresenceNotifier;
        RoomMessagingService messaging = new(stores.RoomAccess, stores.Timeline, memberDirectory, realtime, time, logger, storageStore, stores.SendPrecheck, organizationStore, presenceNotifier, receiptsCache);
        RoomSyncService sync = new(stores.RoomAccess, stores.Timeline, memberDirectory, realtime, time);
        ConversationLabelService labels = new(stores.Labels, memberDirectory, realtime, time);
        RoomModerationService moderation = new(stores.Rooms, stores.RoomAccess, stores.Moderation, memberDirectory, realtime, realtime, time, storageStore);
        RoomPreferenceService preferences = new(stores.RoomAccess, stores.Preferences, stores.Pins, stores.Search, memberDirectory, realtime, time);
        RoomBoardService board = new(stores.RoomAccess, stores.Board, memberDirectory, time);
        RoomInvitationService invitations = new(stores.Invitations, stores.Rooms, stores.RoomAccess, memberDirectory, realtime, realtime, time, stores.Preferences);
        ContactRelationshipService contacts = new(stores.Friendships, stores.DirectMessagePolicy, stores.Invitations, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(stores.Oversee, memberDirectory, time);
        RoomPresenceService roomPresence = new(stores.Rooms, stores.RoomAccess, memberDirectory, organizationStore, presenceNotifier, receiptsCache);
        RoomMessageActionService messageActions = new(stores.RoomAccess, stores.Mutations, memberDirectory, realtime, time, logger);
        RoomReactionService reactions = new(stores.RoomAccess, stores.Reactions, memberDirectory, realtime, time, logger);
        return new ChatServices
        {
            RoomBinder = binder,
            RoomCreation = creation,
            RoomMembership = membership,
            Messaging = messaging,
            Sync = sync,
            Labels = labels,
            Moderation = moderation,
            Preferences = preferences,
            Board = board,
            Contacts = contacts,
            Oversee = oversee,
            Presence = roomPresence,
            MessageActions = messageActions,
            Reactions = reactions,
        };
    }
}
