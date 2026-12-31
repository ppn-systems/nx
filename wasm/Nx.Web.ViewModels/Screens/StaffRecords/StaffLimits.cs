// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// The limits of staff records as the portal knows them. The server sets them; a test compares each of these with the
/// server's own.
/// </summary>
public static class StaffLimits
{
    /// <summary>Longest number of a paper, a contract or an account.</summary>
    public const int MaxCode = 32;

    /// <summary>Longest other short text.</summary>
    public const int MaxText = 200;

    /// <summary>Longest text of an event and of the leaving reason.</summary>
    public const int MaxLongText = 1_000;

    /// <summary>Most contracts and annexes of one person.</summary>
    public const int MaxContracts = 100;

    /// <summary>Most pay rows of one person.</summary>
    public const int MaxPayRows = 100;

    /// <summary>Most events of one person.</summary>
    public const int MaxEvents = 150;

    /// <summary>Most years of one person.</summary>
    public const int MaxYears = 80;

    /// <summary>Largest salary.</summary>
    public const long MaxSalary = 999_999_999_999_999;

    /// <summary>Most days off in a year, in tenths.</summary>
    public const int MaxDaysOffTenths = 3_660;

    /// <summary>Most hours of overtime in a year, in tenths.</summary>
    public const int MaxOvertimeTenths = 87_840;

    /// <summary>Earliest year of a date.</summary>
    public const int MinYear = 1900;

    /// <summary>Latest year of a date.</summary>
    public const int MaxYear = 2999;

    /// <summary>Longest retention term.</summary>
    public const int MaxRetentionMonths = 1_200;
}
