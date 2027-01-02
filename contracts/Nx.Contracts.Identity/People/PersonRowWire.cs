// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Contracts.Identity.People;

/// <summary>One person of the list of people; it holds no protected value.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PersonRowWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static PersonRowWire Create() => new();

    /// <summary>Record id; empty for an account without a record.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Account id; empty for a person who does not sign in.</summary>
    [SerializeOrder(1)]
    public Guid AccountMemberId { get; set; }

    /// <summary>Name of the record, else the display name of the account.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Display name of the account, when there is a record too.</summary>
    [SerializeOrder(3)]
    public string AccountName { get; set; } = string.Empty;

    /// <summary>E-mail of the account, for a caller who may see it.</summary>
    [SerializeOrder(4)]
    public string AccountEmail { get; set; } = string.Empty;

    /// <summary>Contact e-mail of the record.</summary>
    [SerializeOrder(5)]
    public string ContactEmail { get; set; } = string.Empty;

    /// <summary>Employee code.</summary>
    [SerializeOrder(6)]
    public string EmployeeCode { get; set; } = string.Empty;

    /// <summary>Position.</summary>
    [SerializeOrder(7)]
    public string Position { get; set; } = string.Empty;

    /// <summary>Department.</summary>
    [SerializeOrder(8)]
    public string Department { get; set; } = string.Empty;

    /// <summary>Leaving date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(9)]
    public int LeavingDate { get; set; }

    /// <summary>Expiry of the contract that counts as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(10)]
    public int ContractExpiry { get; set; }

    /// <summary>Fields of the legal minimum that are lacking; all of them without a record.</summary>
    [SerializeOrder(11)]
    public StaffMissingFields Missing { get; set; }

    /// <summary>Picture the account's member set of themselves; empty for none or no account.</summary>
    [SerializeOrder(12)]
    public Guid AccountAvatarObjectId { get; set; }

    /// <summary>Day work began as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(13)]
    public int StartDate { get; set; }
}
