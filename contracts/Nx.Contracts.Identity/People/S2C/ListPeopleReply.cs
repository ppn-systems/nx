// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Paging;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Contracts.Identity.People.S2C;

/// <summary>Reply to <see cref="C2S.ListPeople"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPeopleReply : PacketBase<ListPeopleReply>, IPacketStaticOpcode, IPagedReply
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListPeopleReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether protected values work.</summary>
    [SerializeOrder(1)]
    public StaffProtectionState Protection { get; set; }

    /// <summary>The page.</summary>
    [SerializeOrder(2)]
    public PersonRowWire[] People { get; set; } = [];

    /// <summary>The accounts of the people on the page, for a caller with the administrative list right; else empty.</summary>
    [SerializeOrder(3)]
    public AdminMemberWire[] Accounts { get; set; } = [];

    /// <summary>Whether another page follows.</summary>
    [SerializeOrder(4)]
    public bool HasMore { get; set; }

    /// <summary>Cursor of the next page.</summary>
    [SerializeOrder(5)]
    public string NextName { get; set; } = string.Empty;

    /// <summary>Cursor of the next page.</summary>
    [SerializeOrder(6)]
    public Guid NextRecordId { get; set; }

    /// <summary>Cursor of the next page.</summary>
    [SerializeOrder(7)]
    public Guid NextAccountId { get; set; }

    /// <inheritdoc />
    [SerializeOrder(8)]
    public int Total { get; set; }

    /// <inheritdoc />
    [SerializeOrder(9)]
    public bool TotalIsMore { get; set; }

    /// <summary>
    /// On numbered pages, the departments of the records the caller may read, the most used first; at most 200. Empty by cursor
    /// and for a caller who reads accounts only.
    /// </summary>
    [SerializeOrder(10)]
    public string[] Departments { get; set; } = [];
}
