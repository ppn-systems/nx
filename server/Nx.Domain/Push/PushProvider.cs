// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Push;

/// <summary>Push delivery provider stored in <c>push_device.provider</c>.</summary>
public enum PushProvider : short
{
    /// <summary>Google Firebase Cloud Messaging (Android and iOS).</summary>
    Fcm = 1,

    /// <summary>Apple Push Notification service (macOS).</summary>
    Apns = 2,

    /// <summary>Windows Push Notification Services (Windows).</summary>
    Wns = 3,
}
