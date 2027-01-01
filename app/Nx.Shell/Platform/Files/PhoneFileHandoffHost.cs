// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform.Files.Abstractions;

namespace Nx.Shell.Platform.Files;

/// <summary>
/// The Android and iOS heads set this before the shell starts; <see langword="null"/> keeps the desktop handling of files.
/// </summary>
public static class PhoneFileHandoffHost
{
    /// <summary>Gets or sets the handoff supplied by a phone head.</summary>
    public static IPhoneFileHandoff? Handoff { get; set; }
}
