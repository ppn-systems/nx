// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Lists the people of the organization, 50 a page, by name: every staff record, with its account, and every account without one.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPeople : PacketBase<ListPeople>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Search"/>.</summary>
    public const int MaxSearch = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="AfterName"/>.</summary>
    public const int MaxAfterName = 512;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListPeople;

    /// <summary>Unaccented search over name, employee code, position, department, contact e-mail and the account; empty for all.</summary>
    [SerializeOrder(0)]
    public string Search { get; set; } = string.Empty;

    /// <summary>Working, left or both.</summary>
    [SerializeOrder(1)]
    public StaffEmploymentFilter Employment { get; set; }

    /// <summary>Only people whose record lacks a field of the legal minimum.</summary>
    [SerializeOrder(2)]
    public bool MissingOnly { get; set; }

    /// <summary>Only contracts that expire within this many days or already have; <c>0</c> is off.</summary>
    [SerializeOrder(3)]
    public int ContractExpiringDays { get; set; }

    /// <summary>Only records whose retention term is over.</summary>
    [SerializeOrder(4)]
    public bool RetentionOverOnly { get; set; }

    /// <summary>Whether and how the person signs in.</summary>
    [SerializeOrder(5)]
    public PeopleSignInFilter SignIn { get; set; }

    /// <summary>One person by record; the filters do not apply. Empty for the list.</summary>
    [SerializeOrder(6)]
    public Guid RecordId { get; set; }

    /// <summary>One person by account; the filters do not apply. Empty for the list.</summary>
    [SerializeOrder(7)]
    public Guid AccountMemberId { get; set; }

    /// <summary>Cursor of the previous page; empty for the first.</summary>
    [SerializeOrder(8)]
    public string AfterName { get; set; } = string.Empty;

    /// <summary>Cursor of the previous page.</summary>
    [SerializeOrder(9)]
    public Guid AfterRecordId { get; set; }

    /// <summary>Cursor of the previous page.</summary>
    [SerializeOrder(10)]
    public Guid AfterAccountId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Search, MaxSearch))
        {
            failureReason = "Search exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.AfterName, MaxAfterName))
        {
            failureReason = "AfterName exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
