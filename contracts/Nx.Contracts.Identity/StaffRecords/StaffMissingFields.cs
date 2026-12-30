// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>The fields of the legal minimum that a record lacks; the name is always there.</summary>
[Flags]
public enum StaffMissingFields : int
{
    /// <summary>Nothing is missing.</summary>
    None = 0,

    /// <summary>Gender.</summary>
    Gender = 1,

    /// <summary>Birth date.</summary>
    BirthDate = 2,

    /// <summary>Nationality.</summary>
    Nationality = 4,

    /// <summary>Residence.</summary>
    Residence = 8,

    /// <summary>ID card or passport number.</summary>
    IdNumber = 16,

    /// <summary>Qualification.</summary>
    Qualification = 32,

    /// <summary>Position.</summary>
    Position = 64,

    /// <summary>A contract.</summary>
    Contract = 128,

    /// <summary>Start date.</summary>
    StartDate = 256,

    /// <summary>The answer on social insurance.</summary>
    SocialInsurance = 512,

    /// <summary>A salary.</summary>
    Salary = 1024,
}
