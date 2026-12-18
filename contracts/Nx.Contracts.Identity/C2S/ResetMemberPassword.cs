// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Organization-admin request resetting a member's password; the member must change it on next sign-in.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ResetMemberPassword : PacketBase<ResetMemberPassword>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ResetMemberPassword;

    /// <summary>Target member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Temporary password (cleared server-side after use).</summary>
    [SerializeOrder(1)]
    public string NewPassword { get; set; } = string.Empty;
}
