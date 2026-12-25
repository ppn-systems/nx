// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetLocalDataKeyShare"/>. <see cref="KeyShare"/> is a secret: it opens nothing without the device's
/// own key, and it is never logged.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetLocalDataKeyShareReply : PacketBase<GetLocalDataKeyShareReply>, IPacketStaticOpcode
{
    /// <summary>The length of a key share in bytes.</summary>
    public const int KeyShareLength = 32;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetLocalDataKeyShareReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary><see cref="KeyShareLength"/> bytes when <see cref="Status"/> is <see cref="OpStatus.Ok"/>, otherwise empty.</summary>
    [SerializeOrder(1)]
    public byte[] KeyShare { get; set; } = [];
}
