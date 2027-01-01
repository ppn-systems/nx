// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Application.Omnichannel.Accounts;

/// <summary>
/// Connects channel accounts of platforms linked by access token. The token is write-only: validated by format only, encrypted
/// with <see cref="IPageTokenProtector"/> before it reaches the store, and never logged, audited or returned. The organization
/// always comes from the authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed class AccessTokenAccountService : IAccessTokenAccountService
{
    private readonly IChannelAccountStore _accounts;
    private readonly IAccessTokenAccountStore _tokenAccounts;
    private readonly IPageTokenProtector? _protector;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="AccessTokenAccountService"/>; a <see langword="null"/> protector (no Messenger key) makes connect unavailable.</summary>
    public AccessTokenAccountService(
        IChannelAccountStore accounts,
        IAccessTokenAccountStore tokenAccounts,
        IPageTokenProtector? protector,
        CallerAccessGuard guard,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(tokenAccounts);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _tokenAccounts = tokenAccounts;
        _protector = protector;
        _guard = guard;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ConnectAccessTokenAccountAsync(
        RequestContext context,
        ChannelKind kind,
        Guid channelAccountId,
        string externalAccountId,
        string displayName,
        string accessToken,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ChannelCapabilities capabilities = ChannelCapabilitiesTable.For(kind);
        if (capabilities.Linking != AccountLinking.AccessToken)
        {
            return OpStatus.Invalid;
        }

        if (_protector is null)
        {
            _logger.PageTokenKeyUnavailable();
            return OpStatus.Unavailable;
        }

        string externalId = (externalAccountId ?? string.Empty).Trim();
        string token = (accessToken ?? string.Empty).Trim();
        if (!AccessTokenCredentials.IsValidToken(token))
        {
            return OpStatus.Invalid;
        }

        string name = string.Empty;
        bool hasName = !string.IsNullOrWhiteSpace(displayName);
        if (hasName && !AccessTokenCredentials.TryNormalizeDisplayName(displayName, out name))
        {
            return OpStatus.Invalid;
        }

        ChannelAccountRecord? existing;
        if (channelAccountId != Guid.Empty)
        {
            existing = await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
            if (existing is null || existing.Kind != kind)
            {
                return OpStatus.NotFound;
            }

            if (externalId.Length != 0 && !string.Equals(externalId, existing.ExternalAccountUid, StringComparison.Ordinal))
            {
                return OpStatus.Invalid;
            }

            externalId = existing.ExternalAccountUid ?? string.Empty;
            if (!hasName)
            {
                name = existing.DisplayName;
            }
        }
        else
        {
            if (!AccessTokenCredentials.IsValidExternalAccountId(externalId, capabilities.ExternalAccountIdFormat) || !hasName)
            {
                return OpStatus.Invalid;
            }

            existing = await _accounts
                .FindChannelAccountByExternalUidAsync(context.OrganizationId, kind, externalId, ct)
                .ConfigureAwait(false);
        }

        Guid accountId = existing?.Id ?? Guid.CreateVersion7();
        byte[] blob = _protector.Protect(context.OrganizationId, accountId, token);
        DateTimeOffset now = _time.GetUtcNow();
        ChannelAccountRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = accountId,
            Kind = kind,
            DisplayName = name,
            ExternalAccountUid = externalId,
            State = ChannelAccountState.Active,
            StateReason = string.Empty,
            CreatedByMemberId = existing?.CreatedByMemberId ?? context.MemberId,
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
            LastConnectedAt = now,
            ManagerMemberId = existing?.ManagerMemberId,
        };

        AccessTokenAccountChange change = await _tokenAccounts
            .ConnectAccessTokenAccountAsync(record, blob, context.MemberId, now, existing is not null, ct)
            .ConfigureAwait(false);
        if (change == AccessTokenAccountChange.Conflict)
        {
            return OpStatus.Conflict;
        }

        if (change == AccessTokenAccountChange.NotFound)
        {
            return OpStatus.NotFound;
        }

        _logger.ChannelAccountConnected(context.OrganizationId.Value, context.MemberId.Value, accountId);
        return OpStatus.Ok;
    }
}
