// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;

namespace Nx.UI.Core.Contacts;

/// <summary>
/// Client representation of a member's personal and business profile.
/// </summary>
public sealed record MemberProfileModel
{
    /// <summary>Member identifier.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Work email address.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>Optional phone number.</summary>
    public string PhoneNumber { get; init; } = string.Empty;

    /// <summary>Optional business description or bio.</summary>
    public string BioDescription { get; init; } = string.Empty;

    /// <summary>Optional gender.</summary>
    public MemberGender Gender { get; init; }

    /// <summary>Day of birth (<c>1..31</c>) or <c>0</c>.</summary>
    public byte BirthDay { get; init; }

    /// <summary>Month of birth (<c>1..12</c>) or <c>0</c>.</summary>
    public byte BirthMonth { get; init; }

    /// <summary>Year of birth or <c>0</c>.</summary>
    public short BirthYear { get; init; }

    /// <summary>S3-backed avatar object identifier.</summary>
    public Guid AvatarObjectId { get; init; }

    /// <summary>S3-backed cover image object identifier.</summary>
    public Guid CoverObjectId { get; init; }

    /// <summary>Decoded avatar image bytes, if cached or uploaded.</summary>
    public byte[]? AvatarBytes { get; init; }

    /// <summary>Decoded cover banner image bytes, if cached or uploaded.</summary>
    public byte[]? CoverBytes { get; init; }
}
