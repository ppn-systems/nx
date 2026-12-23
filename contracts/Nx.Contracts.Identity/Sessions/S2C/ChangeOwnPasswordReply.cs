// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>Reply to <see cref="C2S.ChangeOwnPassword"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChangeOwnPasswordReply : PacketBase<ChangeOwnPasswordReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ChangeOwnPasswordReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The length the organization asks for, when the new password was too short; else <c>0</c>.</summary>
    [SerializeOrder(1)]
    public int MinPasswordLength { get; set; }
}
