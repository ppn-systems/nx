// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Shell.Platform;

/// <summary>
/// The Android and iOS heads set this before the shell starts; <see langword="null"/> signs in with the machine name.
/// </summary>
public static class PhoneDeviceNameHost
{
    /// <summary>Gets or sets the name a phone head put together with <see cref="PhoneDeviceName"/>.</summary>
    public static string? Name { get; set; }
}
