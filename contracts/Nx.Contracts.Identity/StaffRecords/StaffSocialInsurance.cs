// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Answer to whether somebody pays social insurance.</summary>
public enum StaffSocialInsurance : byte
{
    /// <summary>Not answered.</summary>
    NotAnswered = 0,

    /// <summary>Does not.</summary>
    No = 1,

    /// <summary>Does, since a given date.</summary>
    Yes = 2,
}
