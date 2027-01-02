// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>What a recall by provider id found.</summary>
public enum RecallByProviderIdResult
{
    /// <summary>No such message in the thread (it may not be applied yet).</summary>
    NotFound,

    /// <summary>The message is now recalled.</summary>
    Marked,

    /// <summary>The message was recalled before; nothing changed.</summary>
    AlreadyRecalled,
}

/// <summary>
/// Persistence port for applying recall and reaction state to stored messages.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IChannelMessageStateStore
{
    /// <summary>Sets the customer's or the agents' reaction; returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> SetReactionAsync(
        OrganizationId organizationId,
        Guid messageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default);

    /// <summary>Sets the customer's or the agents' reaction by provider message id in a thread.</summary>
    Task<RecallByProviderIdResult> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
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

    /// <summary>
    /// <see cref="MarkRecalledByProviderIdAsync"/> that also tells a message recalled before from one that is not there. A store
    /// that cannot tell answers <see cref="RecallByProviderIdResult.NotFound"/> for both.
    /// </summary>
    async Task<RecallByProviderIdResult> RecallByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default)
        => await this.MarkRecalledByProviderIdAsync(organizationId, channelAccountId, providerThreadId, providerMessageId, at, ct).ConfigureAwait(false)
            ? RecallByProviderIdResult.Marked
            : RecallByProviderIdResult.NotFound;
}
