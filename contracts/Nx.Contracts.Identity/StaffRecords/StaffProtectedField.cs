// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>A value of a staff record that is stored encrypted and opened one at a time.</summary>
public enum StaffProtectedField : byte
{
    /// <summary>Not given.</summary>
    NotGiven = 0,

    /// <summary>ID card or passport number.</summary>
    IdNumber = 1,

    /// <summary>Tax code.</summary>
    TaxCode = 2,

    /// <summary>Bank account number.</summary>
    AccountNumber = 3,

    /// <summary>Every salary of the pay rows.</summary>
    Salary = 4,
}
