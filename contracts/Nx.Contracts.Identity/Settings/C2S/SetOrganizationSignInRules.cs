// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Settings.C2S;

/// <summary>Organization-admin request replacing the organization's sign-in rules. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationSignInRules : PacketBase<SetOrganizationSignInRules>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationSignInRules;

    /// <summary>Shortest password that can be set (8 to 64).</summary>
    [SerializeOrder(0)]
    public int MinPasswordLength { get; set; }

    /// <summary>Days without use after which a session ends (1 to 30).</summary>
    [SerializeOrder(1)]
    public int SessionIdleDays { get; set; }

    /// <summary>Days after sign-in at which a session ends at the latest (1 to 90, not below the idle value).</summary>
    [SerializeOrder(2)]
    public int SessionMaxDays { get; set; }

    /// <summary>Devices per member at the same time (1 to 20); <c>0</c> is no limit.</summary>
    [SerializeOrder(3)]
    public int MaxDevices { get; set; }

    /// <summary>The version the caller read; a save over any other version is refused.</summary>
    [SerializeOrder(4)]
    public int ExpectedVersion { get; set; }
}
