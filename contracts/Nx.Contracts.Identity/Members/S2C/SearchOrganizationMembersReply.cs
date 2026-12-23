// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Members.S2C;

/// <summary>
/// Reply to <see cref="C2S.SearchOrganizationMembers"/> carrying one page of matching active members.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SearchOrganizationMembersReply : PacketBase<SearchOrganizationMembersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SearchOrganizationMembersReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Matching members, ordered by name.</summary>
    [SerializeOrder(1)]
    public OrganizationMemberWire[] Members { get; set; } = [];

    /// <summary>True when more members match after this page.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <summary>Sort name of the last member, to ask for the next page; empty when there is none.</summary>
    [SerializeOrder(3)]
    public string NextSortName { get; set; } = string.Empty;

    /// <summary>Id of the last member, to ask for the next page; <see cref="Guid.Empty"/> when there is none.</summary>
    [SerializeOrder(4)]
    public Guid NextMemberId { get; set; }
}
