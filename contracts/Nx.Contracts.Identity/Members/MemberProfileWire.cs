// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Members;

/// <summary>
/// Packable wire representation of an organization member's profile.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MemberProfileWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static MemberProfileWire Create() => new();

    /// <summary>Unique member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Work email address.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Optional phone number.</summary>
    [SerializeOrder(3)]
    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Optional business description or bio.</summary>
    [SerializeOrder(4)]
    public string BioDescription { get; set; } = string.Empty;

    /// <summary>Optional gender.</summary>
    [SerializeOrder(5)]
    public MemberGender Gender { get; set; }

    /// <summary>Day of birth (<c>1..31</c>) or <c>0</c> if unset.</summary>
    [SerializeOrder(6)]
    public byte BirthDay { get; set; }

    /// <summary>Month of birth (<c>1..12</c>) or <c>0</c> if unset.</summary>
    [SerializeOrder(7)]
    public byte BirthMonth { get; set; }

    /// <summary>Year of birth or <c>0</c> if unset.</summary>
    [SerializeOrder(8)]
    public short BirthYear { get; set; }

    /// <summary>S3-backed avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(9)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>S3-backed cover image object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(10)]
    public Guid CoverObjectId { get; set; }
}
