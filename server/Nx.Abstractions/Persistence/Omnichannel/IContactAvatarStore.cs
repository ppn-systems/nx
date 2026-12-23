// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for the re-hosted avatar of an omnichannel contact.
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
    /// deletion in the same transaction when no contact and no message references it.
    /// </summary>
    Task<bool> SetContactAvatarAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid objectId,
        string sourceHash,
        CancellationToken ct = default);
}
