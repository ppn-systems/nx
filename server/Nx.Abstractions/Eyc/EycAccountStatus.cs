// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Registration status of an account in EYC.
/// </summary>
public enum EycAccountStatus
{
    /// <summary>Account is registered and active.</summary>
    Registered = 1,

    /// <summary>Account is disabled in EYC.</summary>
    Disabled = 2,

    /// <summary>Account is not registered in EYC.</summary>
    NotRegistered = 3,
}
