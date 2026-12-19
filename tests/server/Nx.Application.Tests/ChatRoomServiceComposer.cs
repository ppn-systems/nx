// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Chat;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Composes <see cref="ChatRoomService"/> from an <see cref="InMemoryChatStore"/> the same way the host does.</summary>
internal static class ChatRoomServiceComposer
{
    internal static ChatRoomService Create(
        InMemoryChatStore chatStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        IStorageObjectStore? storageStore = null,
        IOrganizationStore? organizations = null,
        IRoomPresenceNotifier? presence = null)
    {
        RoomLifecycleService lifecycle = new(chatStore, memberDirectory, realtime, realtime, time, NullLogger<ChatRoomService>.Instance, chatStore);
        RoomMessagingService messaging = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger<ChatRoomService>.Instance, storageStore, new InMemorySendPrecheckStore(chatStore, chatStore, memberDirectory), organizations, presence);
        RoomSyncService sync = new(chatStore, chatStore, memberDirectory, realtime, time);
        ConversationLabelService labels = new(chatStore, memberDirectory, realtime, time);
        RoomModerationService moderation = new(chatStore, chatStore, memberDirectory, realtime, realtime, time, storageStore);
        RoomPreferenceService preferences = new(chatStore, chatStore, chatStore, chatStore, memberDirectory, realtime, time);
        RoomBoardService board = new(chatStore, chatStore, memberDirectory, time);
        RoomInvitationService invitations = new(chatStore, chatStore, memberDirectory, realtime, realtime, time, chatStore);
        ContactRelationshipService contacts = new(chatStore, chatStore, chatStore, memberDirectory, realtime, invitations, time);
        RoomOverseeService oversee = new(chatStore, memberDirectory, time);
        RoomPresenceService roomPresence = new(chatStore, memberDirectory, organizations, presence);
        RoomMessageActionService messageActions = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger<ChatRoomService>.Instance);
        RoomReactionService reactions = new(chatStore, chatStore, memberDirectory, realtime, time, NullLogger<ChatRoomService>.Instance);
        return new ChatRoomService(lifecycle, lifecycle, messaging, sync, labels, moderation, preferences, board, contacts, oversee, roomPresence, messageActions, reactions);
    }
}
