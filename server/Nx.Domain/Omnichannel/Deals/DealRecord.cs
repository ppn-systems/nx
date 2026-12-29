// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>One deal of a customer.</summary>
public sealed record DealRecord
{
    /// <summary>Gets the deal id.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the contact the deal belongs to.</summary>
    public Guid ContactId { get; init; }

    /// <summary>Gets the step the deal stands on.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets what the customer needs, as an agent wrote it. Personal data: never logged, pushed or audited.</summary>
    public string Need { get; init; } = string.Empty;

    /// <summary>Gets the amount in whole đồng, or <see langword="null"/> when none was entered. Never logged or audited.</summary>
    public long? Amount { get; init; }

    /// <summary>Gets the outcome.</summary>
    public DealOutcome Outcome { get; init; }

    /// <summary>Gets why the deal was lost.</summary>
    public DealLostReason LostReason { get; init; }

    /// <summary>Gets the member who opened the deal; <see langword="null"/> = the system.</summary>
    public Guid? OpenedBy { get; init; }

    /// <summary>Gets the channel account the deal began on; empty for a customer without a conversation.</summary>
    public Guid ChannelAccountId { get; init; }

    /// <summary>Gets when the deal was opened.</summary>
    public DateTimeOffset OpenedAt { get; init; }

    /// <summary>Gets when the deal was last changed.</summary>
    public DateTimeOffset ChangedAt { get; init; }

    /// <summary>Gets when the deal was closed; <see langword="null"/> while open.</summary>
    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>Gets the member who closed the deal.</summary>
    public Guid? ClosedBy { get; init; }

    /// <summary>Gets the version every write names.</summary>
    public long Version { get; init; }
}
