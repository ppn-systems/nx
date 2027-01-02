// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Push;

/// <summary>
/// Client platform of a registered push device. The numbers are stored in <c>push_device.platform</c>.
/// </summary>
public enum PushPlatform : byte
{
    /// <summary>Android.</summary>
    Android = 1,

    /// <summary>iOS.</summary>
    Ios = 2,

    /// <summary>macOS.</summary>
    MacOs = 3,

    /// <summary>Windows.</summary>
    Windows = 4,
}
