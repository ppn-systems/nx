// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common;

/// <summary>
/// Diagnostic client platform reported in <see cref="Wire.C2S.WireHello"/>.
/// </summary>
public enum ClientPlatform : byte
{
    /// <summary>Unspecified platform.</summary>
    Unknown = 0,

    /// <summary>Windows desktop client.</summary>
    Windows = 1,

    /// <summary>macOS desktop client.</summary>
    MacOs = 2,

    /// <summary>Android mobile client.</summary>
    Android = 3,

    /// <summary>iOS mobile client.</summary>
    Ios = 4,

    /// <summary>Browser-hosted administration portal (Blazor WebAssembly).</summary>
    Web = 5,
}
