// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Roles.C2S;

/// <summary>
/// Organization-admin request deleting a organization (non-system) RBAC role by slug.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteOrganizationRole : PacketBase<DeleteOrganizationRole>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Slug"/>; must equal <c>IdentityValidationPolicy.MaxSlugLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxSlug = 48 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.DeleteOrganizationRole;

    /// <summary>Canonical lowercase slug of the organization role to delete.</summary>
    [SerializeOrder(0)]
    public string Slug { get; set; } = string.Empty;

    /// <summary>The revision of the role the caller saw.</summary>
    [SerializeOrder(1)]
    public long BaseRevision { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Slug, MaxSlug))
        {
            failureReason = "Slug exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
