// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel;

/// <summary>Raw provider event queued by a connector for Nx.Host processing.</summary>
public sealed record InboundEventRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Event identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Source channel account.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Provider-unique dedupe key.</summary>
    public required string ProviderEventKey { get; init; }

    /// <summary>Provider payload as JSON.</summary>
    public required string PayloadJson { get; init; }

    /// <summary>UTC receive time.</summary>
    public DateTimeOffset ReceivedAt { get; init; }

    /// <summary>Processing attempts so far.</summary>
    public int Attempts { get; init; }
}
