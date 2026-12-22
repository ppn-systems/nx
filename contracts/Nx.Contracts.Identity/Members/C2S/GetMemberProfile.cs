// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Members.C2S;

/// <summary>
/// Requests a member's profile inside the caller's organization (or the caller's own profile when <see cref="TargetMemberId"/> is empty).
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetMemberProfile : PacketBase<GetMemberProfile>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetMemberProfile;

    /// <summary>Target member identifier, or <see cref="Guid.Empty"/> for the caller's own profile.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }
}
