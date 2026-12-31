// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Push.Abstractions;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Push;

/// <summary>
/// Process-wide hook where a platform head (Android, iOS) installs its <see cref="IPushTokenSource"/> and
/// application id before the shell starts. Desktop heads leave the defaults (no-op token source).
/// </summary>
public static class PushRegistrationHost
{
    /// <summary>Platform push token source; defaults to a no-op source.</summary>
    public static IPushTokenSource TokenSource { get; set; } = new NullPushTokenSource();

    /// <summary>Client application id (Android package name or iOS bundle id) sent with the token.</summary>
    public static string AppId { get; set; } = string.Empty;

    /// <summary>Device id store; defaults to the per-scope file store.</summary>
    public static IPushDeviceIdStore DeviceIds { get; set; } = new FilePushDeviceIdStore();

    /// <summary>Returns <see langword="true"/> when a real (non no-op) token source is installed.</summary>
    public static bool IsActive => TokenSource is not NullPushTokenSource;
}
