// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Identity.Push;

/// <summary>
/// Client platform of a registered push device. Numeric values match the server push platform column.
/// </summary>
public enum PushDevicePlatform : byte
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
