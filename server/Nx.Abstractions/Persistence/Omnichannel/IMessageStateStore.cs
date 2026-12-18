// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for applying recall and reaction state to stored messages.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IMessageStateStore
{
    /// <summary>Marks a message recalled; returns <see langword="false"/> when it is missing, a note, or already recalled.</summary>
    Task<bool> MarkRecalledAsync(OrganizationId organizationId, Guid messageId, DateTimeOffset at, CancellationToken ct = default);

    /// <summary>Sets the customer's or the agents' reaction; returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> SetReactionAsync(
        OrganizationId organizationId,
        Guid messageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default);

    /// <summary>Marks the message with a provider id in a thread recalled (customer undo); returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> MarkRecalledByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default);

    /// <summary>Sets the customer's reaction on the message with a provider id in a thread; returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        Reaction reaction,
        CancellationToken ct = default);
}
