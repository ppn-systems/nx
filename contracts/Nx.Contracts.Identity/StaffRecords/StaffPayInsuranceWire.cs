// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Pay and insurance section of a staff record; tax code and account number are never here.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffPayInsuranceWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffPayInsuranceWire Create() => new();

    /// <summary>Answer on social insurance.</summary>
    [SerializeOrder(0)]
    public StaffSocialInsurance SocialInsurance { get; set; }

    /// <summary>First date of social insurance as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(1)]
    public int SocialInsuranceSince { get; set; }

    /// <summary>Whether a tax code is entered.</summary>
    [SerializeOrder(2)]
    public bool HasTaxCode { get; set; }

    /// <summary>Bank.</summary>
    [SerializeOrder(3)]
    public string Bank { get; set; } = string.Empty;

    /// <summary>Whether an account number is entered.</summary>
    [SerializeOrder(4)]
    public bool HasAccountNumber { get; set; }
}
