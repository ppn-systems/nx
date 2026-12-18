// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Push;

/// <summary>A registered push device for one organization member.</summary>
public sealed record PushDeviceRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Device row identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Owning member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Optional device session the token was registered from.</summary>
    public Guid? DeviceSessionId { get; init; }

    /// <summary>Delivery provider.</summary>
    public required PushProvider Provider { get; init; }

    /// <summary>Client platform.</summary>
    public required PushPlatform Platform { get; init; }

    /// <summary>Provider token (FCM/APNs) or WNS channel URI. Never logged.</summary>
    public required string Token { get; init; }

    /// <summary>Client application identifier.</summary>
    public string AppId { get; init; } = string.Empty;

    /// <summary>Device locale (<c>vi-VN</c> default, <c>en-US</c>).</summary>
    public string Locale { get; init; } = "vi-VN";

    /// <summary>Creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Last update timestamp.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Last accepted delivery timestamp.</summary>
    public DateTimeOffset? LastSuccessAt { get; init; }

    /// <summary>Timestamp the provider declared the token dead.</summary>
    public DateTimeOffset? InvalidatedAt { get; init; }
}
