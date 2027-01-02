// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Chat.Board;
using Nx.Application.Chat.Messages;
using Nx.Application.Chat.Rooms;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Storage;

namespace Nx.Application.Tests.Chat;

/// <summary>Composes <see cref="ChatTestServices"/> from an <see cref="InMemoryChatStore"/> the same way the host does.</summary>
internal static class ChatTestServicesFactory
{
    internal static ChatTestServices Create(
        InMemoryChatStore chatStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        IStorageObjectStore? storageStore = null,
        IRoomPresenceNotifier? presence = null)
    {
        storageStore ??= new InMemoryStorageObjectStore();
        presence ??= new SilentPresenceNotifier();
        RoomCreationService creation = new(chatStore, memberDirectory, realtime, realtime, time, NullLogger.Instance);
        RoomMembershipService membership = new(chatStore, chatStore, memberDirectory, realtime, realtime, time);
        ConnectionRoomBinder binder = new(chatStore, realtime);
        RoomMessagingService messaging = new(chatStore, chatStore, realtime, time, NullLogger.Instance, storageStore, new InMemorySendPrecheckStore(chatStore, chatStore, memberDirectory), presence);
        RoomSyncService sync = new(chatStore, chatStore, memberDirectory, realtime, time, chatStore);
        ConversationLabelService labels = new(chatStore, memberDirectory, realtime, time);
        RoomModerationService moderation = new(chatStore, chatStore, chatStore, realtime, realtime, time, storageStore);
        RoomPreferenceService preferences = new(chatStore, chatStore, chatStore, chatStore, memberDirectory, realtime, time);
        RoomBoardService board = new(chatStore, chatStore, new InMemorySendPrecheckStore(chatStore, chatStore, memberDirectory), time);
        RoomInvitationService invitations = new(chatStore, chatStore, chatStore, memberDirectory, realtime, realtime, time);
        FriendshipService contacts = new(chatStore, chatStore, chatStore, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(chatStore, memberDirectory, time);
        RoomPresenceService roomPresence = new(chatStore, chatStore, presence);
        RoomMessageActionService messageActions = new(chatStore, chatStore, realtime, time, NullLogger.Instance);
        RoomReactionService reactions = new(chatStore, chatStore, realtime, time, NullLogger.Instance);
        return new ChatTestServices(binder, creation, membership, messaging, sync, labels, moderation, preferences, board, contacts, oversee, roomPresence, messageActions, reactions);
    }
}
