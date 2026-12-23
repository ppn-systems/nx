// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Settings.S2C;

/// <summary>Unsolicited server push to every member of an organization after its name or logo changed.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OrganizationProfileChangedEvent : PacketBase<OrganizationProfileChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.OrganizationProfileChangedEvent;

    /// <summary>Current display name of the organization.</summary>
    [SerializeOrder(0)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Current logo object, or <see cref="Guid.Empty"/> when there is none.</summary>
    [SerializeOrder(1)]
    public Guid LogoObjectId { get; set; }
}
