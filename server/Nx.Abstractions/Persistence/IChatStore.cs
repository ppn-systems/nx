// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Composite persistence port for organization-isolated internal chat rooms, memberships, messages, read cursors, and push outbox.
/// Consumers should prefer the narrower segregated interfaces when possible.
/// </summary>
public interface IChatStore
    : IRoomStore,
      IRoomTimelineStore,
      INotificationOutboxStore,
      IConversationLabelStore,
      IRoomManagementStore,
      IContactRelationshipStore
{
}
