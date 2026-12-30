// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Links a record to an account, or unlinks it (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetStaffRecordAccount : PacketBase<SetStaffRecordAccount>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetStaffRecordAccount;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Account, or empty to unlink.</summary>
    [SerializeOrder(2)]
    public Guid MemberId { get; set; }
}
