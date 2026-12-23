// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Settings.C2S;

/// <summary>Organization-admin request setting, replacing or removing the organization logo. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationLogo : PacketBase<SetOrganizationLogo>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationLogo;

    /// <summary>A committed logo object of this organization, or <see cref="Guid.Empty"/> to remove the logo.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }
}
