// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Command updating the authenticated member's own profile details.
/// </summary>
public sealed record UpdateOwnProfileCommand
{
    /// <summary>Updated display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Updated bio or business description.</summary>
    public string BioDescription { get; init; } = string.Empty;

    /// <summary>Updated gender.</summary>
    public MemberGender Gender { get; init; }

    /// <summary>Day of birth (<c>1..31</c>) or <c>0</c>.</summary>
    public byte BirthDay { get; init; }

    /// <summary>Month of birth (<c>1..12</c>) or <c>0</c>.</summary>
    public byte BirthMonth { get; init; }

    /// <summary>Year of birth or <c>0</c>.</summary>
    public short BirthYear { get; init; }

    /// <summary>Updated phone number.</summary>
    public string PhoneNumber { get; init; } = string.Empty;

    /// <summary>Committed S3 avatar object identifier, or <see langword="null"/> to clear.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>Committed S3 cover object identifier, or <see langword="null"/> to clear.</summary>
    public StorageObjectId? CoverObjectId { get; init; }
}
