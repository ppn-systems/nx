// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Push;

/// <summary>
/// Push delivery provider a client device token belongs to. Numeric values match the server push provider
/// column (<c>1</c> FCM, <c>2</c> APNs, <c>3</c> WNS).
/// </summary>
public enum PushDeviceProvider : byte
{
    /// <summary>Google Firebase Cloud Messaging.</summary>
    Fcm = 1,

    /// <summary>Apple Push Notification service.</summary>
    Apns = 2,

    /// <summary>Windows Push Notification Services.</summary>
    Wns = 3,
}
