// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>What happened to one line of an import.</summary>
public enum CustomerImportOutcome : byte
{
    /// <summary>The customer is written, now or by an earlier sending of the same line.</summary>
    Added = 1,

    /// <summary>Another customer has the phone number; nothing is written.</summary>
    NumberInUse = 2,

    /// <summary>The line breaks a rule of a customer added by hand; nothing is written.</summary>
    Invalid = 3,
}
