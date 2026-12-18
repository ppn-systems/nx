// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Phone criterion of a conversation query.
/// </summary>
public enum OmniPhoneFilter : byte
{
    /// <summary>No phone filter.</summary>
    Any = 0,
    /// <summary>Contact has a phone number.</summary>
    HasPhone = 1,
    /// <summary>Contact has no phone number.</summary>
    NoPhone = 2,
}
