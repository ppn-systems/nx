// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Settings.C2S;

/// <summary>Organization-admin request renaming the caller's organization. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationName : PacketBase<SetOrganizationName>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>: the service limit plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 120 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationName;

    /// <summary>New display name of the organization.</summary>
    [SerializeOrder(0)]
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        failureReason = WireBounds.Within(this.Name, MaxName) ? null : "Name exceeds the wire bound.";
        return failureReason is null;
    }
}
