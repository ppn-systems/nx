// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Members;

/// <summary>
/// Packable wire summary of an active member in the caller's organization directory.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OrganizationMemberWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OrganizationMemberWire Create() => new();

    /// <summary>Unique member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Member display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Member email address.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <summary>S3-backed avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }
}
