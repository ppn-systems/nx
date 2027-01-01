// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Paging;

namespace Nx.Contracts.Identity.Audit.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListAuditLog"/> carrying one page of audit entries.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAuditLogReply : PacketBase<ListAuditLogReply>, IPacketStaticOpcode, IPagedReply
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListAuditLogReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Entries, newest first.</summary>
    [SerializeOrder(1)]
    public AuditEntryWire[] Entries { get; set; } = [];

    /// <summary>True when more entries exist beyond this page in the direction asked: older ones, or with <c>AfterId</c> newer ones.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <inheritdoc />
    [SerializeOrder(3)]
    public int Total { get; set; }

    /// <inheritdoc />
    [SerializeOrder(4)]
    public bool TotalIsMore { get; set; }
}
