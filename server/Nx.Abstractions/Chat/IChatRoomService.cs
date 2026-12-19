// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Chat;

/// <summary>
/// Composite application service implementing organization-isolated internal chat rooms, messages, sync, and read state.
/// Consumers should prefer the narrower segregated interfaces when possible.
/// </summary>
public interface IChatRoomService
    : IConnectionRoomBinder,
      IRoomLifecycleService,
      IRoomMessagingService,
      IRoomSyncService,
      IConversationLabelService,
      IRoomManagementService,
      IContactRelationshipService,
      IRoomOverseeService,
      IRoomPresenceService,
      IRoomMessageActionService,
      IRoomReactionService
{
}
