// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Persistence port for channel accounts and their ciphertext session material.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IChannelAccountStore
{
    /// <summary>Creates or updates a channel account (and its global registry row in the same transaction).</summary>
    Task<ChannelAccountRecord> UpsertChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>
    /// Creates an account that points to <see cref="ChannelAccountRecord.EgressProxyId"/>, with its audit row, in one
    /// transaction. Returns <see langword="false"/>, and creates nothing, when the organization no longer has that proxy.
    /// </summary>
    Task<bool> TryCreateProxiedChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default);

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

    /// <summary>
    /// Sets the account to <c>NeedsRelogin</c> because the provider rejected its token, only while it is still <c>Active</c>
    /// and was last connected at <paramref name="lastConnectedAt"/>. Returns <see langword="false"/>, and changes nothing,
    /// when it was reconnected, disconnected or otherwise changed state since it was read.
    /// </summary>
    Task<bool> TryExpireChannelAccountAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        DateTimeOffset? lastConnectedAt,
        string reason,
        CancellationToken ct = default);

    /// <summary>
    /// Records that the calling connector serves these accounts now. Ids of another organization are ignored, and no
    /// account notification is sent.
    /// </summary>
    Task MarkChannelAccountsServedAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default);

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

/// <summary>
/// Persistence port for channel accounts linked by access token: connect and disconnect with the encrypted token, registry row
/// and audit in one transaction. Split from <see cref="IChannelAccountStore"/> to keep every omnichannel port within its method cap.
/// </summary>
public interface IAccessTokenAccountStore
{
    /// <summary>
    /// Creates or updates an account of <see cref="ChannelAccountRecord.Kind"/> as <c>Active</c> with its encrypted token, registry
    /// row and connect audit in one transaction; the audit action is <c>ChannelAccountTokenUpdated</c> when
    /// <paramref name="replacesExistingToken"/> is <see langword="true"/> and <c>ChannelAccountConnected</c> otherwise.
    /// <see cref="AccessTokenAccountChange.NotFound"/> when the id exists but is not an account of that kind in the organization;
    /// <see cref="AccessTokenAccountChange.Conflict"/> when the external account id is already connected.
    /// </summary>
    Task<AccessTokenAccountChange> ConnectAccessTokenAccountAsync(
        ChannelAccountRecord account,
        byte[] encryptedToken,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        bool replacesExistingToken = false,
        CancellationToken ct = default);

    /// <summary>
    /// Disables an account of <paramref name="kind"/> (reason <c>disconnected</c>), wipes its token and audits an applied change.
    /// <see cref="AccessTokenAccountChange.Unchanged"/> when already disabled without material.
    /// </summary>
    Task<AccessTokenAccountChange> DisconnectAccessTokenAccountAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        Guid channelAccountId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
