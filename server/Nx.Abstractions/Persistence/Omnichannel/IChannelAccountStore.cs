// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for channel accounts and their ciphertext session material.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IChannelAccountStore
{
    /// <summary>Creates or updates a channel account (and its global registry row in the same transaction).</summary>
    Task<ChannelAccountRecord> UpsertChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>Gets one channel account, or <see langword="null"/>.</summary>
    Task<ChannelAccountRecord?> GetChannelAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Finds the channel account of the organization that owns the external account uid, or <see langword="null"/>.</summary>
    Task<ChannelAccountRecord?> FindChannelAccountByExternalUidAsync(OrganizationId organizationId, ChannelKind kind, string externalAccountUid, CancellationToken ct = default);

    /// <summary>Lists channel accounts of the organization.</summary>
    Task<IReadOnlyList<ChannelAccountRecord>> ListChannelAccountsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Sets the connection state and reason of a channel account.</summary>
    Task SetChannelAccountStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelAccountState state,
        string reason,
        CancellationToken ct = default);

    /// <summary>Stores ciphertext session material plus the provider account uid and display name.</summary>
    Task SaveSessionMaterialAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        byte[] encryptedMaterial,
        string externalAccountUid,
        string displayName,
        CancellationToken ct = default);

    /// <summary>
    /// Appoints, replaces or clears (<see langword="null"/>) the account manager and audits an applied change in the same
    /// transaction. Returns <see cref="ChannelAccountManagerChange.NotFound"/> for an unknown account or a manager outside the organization.
    /// </summary>
    Task<ChannelAccountManagerChange> SetChannelAccountManagerAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        MemberId? managerMemberId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Gets the ciphertext session material, or <see langword="null"/>.</summary>
    Task<byte[]?> GetSessionMaterialAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);
}
