// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.S2C;

/// <summary>
/// Reply to <see cref="C2S.ProvisionMember"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ProvisionMemberReply : PacketBase<ProvisionMemberReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ProvisionMemberReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Newly provisioned member identifier.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary>Optional one-time invite token when an invite was created.</summary>
    [SerializeOrder(2)]
    public string InviteToken { get; set; } = string.Empty;
}
