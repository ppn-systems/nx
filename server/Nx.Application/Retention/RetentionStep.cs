// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Application.Retention;

/// <summary>The steps of an organization's retention pass, in the order they run; the name is what a failure log carries.</summary>
internal enum RetentionStep
{
    ExpiredMessages,
    ClearedHistory,
    DeviceSessions,
    AuditLog,
    Announcements,
    NotificationOutbox,
    ConnectorCommands,
    PollActions,
    MarkerPushes,
    FriendRequestPeople,
    PushDevices,
    CareFigures,
    RecalledAttachments,
    UnusedProfilePictures,
    UnsentChatFiles,
    UnheldCustomerMedia,
    QueuedObjects,
}
