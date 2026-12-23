// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Settings.S2C;

/// <summary>Reply to <see cref="C2S.GetOrganizationSignInRules"/>. The values are meaningful only when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetOrganizationSignInRulesReply : PacketBase<GetOrganizationSignInRulesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetOrganizationSignInRulesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Shortest password that can be set (8 to 64).</summary>
    [SerializeOrder(1)]
    public int MinPasswordLength { get; set; }

    /// <summary>Days without use after which a session ends (1 to 30).</summary>
    [SerializeOrder(2)]
    public int SessionIdleDays { get; set; }

    /// <summary>Days after sign-in at which a session ends at the latest (1 to 90, not below the idle value).</summary>
    [SerializeOrder(3)]
    public int SessionMaxDays { get; set; }

    /// <summary>Devices per member at the same time (1 to 20); <c>0</c> is no limit.</summary>
    [SerializeOrder(4)]
    public int MaxDevices { get; set; }

    /// <summary>Version of these rules; a save names it.</summary>
    [SerializeOrder(5)]
    public int Version { get; set; }
}
