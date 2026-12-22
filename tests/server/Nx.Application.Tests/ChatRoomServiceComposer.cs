// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Chat;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Composes <see cref="ChatTestServices"/> from an <see cref="InMemoryChatStore"/> the same way the host does.</summary>
internal static class ChatRoomServiceComposer
{
    internal static ChatTestServices Create(
        InMemoryChatStore chatStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        IStorageObjectStore? storageStore = null,
        IOrganizationStore? organizations = null,
        IRoomPresenceNotifier? presence = null)
    {
        storageStore ??= new InMemoryStorageObjectStore();
        presence ??= new SilentPresenceNotifier();
        ChatReceiptsSettingCache receiptsCache = TestDependencies.ReceiptsCache(time, organizations);
        RoomCreationService creation = new(chatStore, memberDirectory, realtime, realtime, time, NullLogger.Instance);
        RoomMembershipService membership = new(chatStore, chatStore, memberDirectory, realtime, realtime, time, chatStore);
        ConnectionRoomBinder binder = new(chatStore, memberDirectory, realtime);
        RoomMessagingService messaging = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger.Instance, storageStore, new InMemorySendPrecheckStore(chatStore, chatStore, memberDirectory), presence, receiptsCache);
        RoomSyncService sync = new(chatStore, chatStore, memberDirectory, realtime, time);
        ConversationLabelService labels = new(chatStore, memberDirectory, realtime, time);
        RoomModerationService moderation = new(chatStore, chatStore, chatStore, memberDirectory, realtime, realtime, time, storageStore);
        RoomPreferenceService preferences = new(chatStore, chatStore, chatStore, chatStore, memberDirectory, realtime, time);
        RoomBoardService board = new(chatStore, chatStore, memberDirectory, time);
        RoomInvitationService invitations = new(chatStore, chatStore, chatStore, memberDirectory, realtime, realtime, time, chatStore);
        ContactRelationshipService contacts = new(chatStore, chatStore, chatStore, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(chatStore, memberDirectory, time);
        RoomPresenceService roomPresence = new(chatStore, chatStore, memberDirectory, presence, receiptsCache);
        RoomMessageActionService messageActions = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger.Instance);
        RoomReactionService reactions = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger.Instance);
        return new ChatTestServices(binder, creation, membership, messaging, sync, labels, moderation, preferences, board, contacts, oversee, roomPresence, messageActions, reactions);
    }
}
