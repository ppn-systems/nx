// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel;

/// <summary>External customer contact unified across channel identities.</summary>
public sealed record OmniContactRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Contact identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Optional phone number.</summary>
    public string? Phone { get; init; }

    /// <summary>Optional avatar storage object.</summary>
    public Guid? AvatarObjectId { get; init; }

    /// <summary>Surviving contact when this contact was merged.</summary>
    public Guid? MergedIntoId { get; init; }

    /// <summary>UTC creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
