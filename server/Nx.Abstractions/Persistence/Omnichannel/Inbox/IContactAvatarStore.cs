// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Persistence.Omnichannel.Inbox;

/// <summary>
/// Persistence port for what a connector learns from a provider profile: the re-hosted avatar of an omnichannel contact and, for a
/// contact without one, its name. Every write announces the contact to the host when it commits.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IContactAvatarStore
{
    /// <summary>Gets the avatar re-hosting state of the contact behind <paramref name="providerUserId"/>, or <see langword="null"/> when no contact exists yet.</summary>
    Task<ContactAvatarState?> GetContactAvatarStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Points a contact at its re-hosted avatar object and records the provider avatar hash. The replaced object is queued for
    /// deletion in the same transaction when no contact and no message references it. Returns <see langword="false"/> for an erased
    /// contact, and the refused object is then queued for deletion instead.
    /// </summary>
    Task<bool> SetContactAvatarAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid objectId,
        string sourceHash,
        CancellationToken ct = default);

    /// <summary>
    /// Gives a contact the name of its provider profile, only while its name is empty or the thread id of one of its identities.
    /// A name an agent set or one the customer's messages gave stays, and so does an erased or merged contact. Returns whether the
    /// name changed.
    /// </summary>
    Task<bool> SetContactProfileNameAsync(
        OrganizationId organizationId,
        Guid contactId,
        string displayName,
        CancellationToken ct = default);
}
