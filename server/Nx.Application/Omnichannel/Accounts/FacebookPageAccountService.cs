// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;

namespace Nx.Application.Omnichannel.Accounts;

/// <summary>
/// Connects a Facebook Page as a channel account. The Page access token is write-only: validated by format only, encrypted with
/// <see cref="IPageTokenProtector"/> before it reaches the store, and never logged, audited or returned. The organization always
/// comes from the authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed class FacebookPageAccountService : IFacebookPageAccountService
{
    private readonly IChannelAccountStore _accounts;
    private readonly IFacebookPageAccountStore? _pages;
    private readonly IPageTokenProtector? _protector;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="FacebookPageAccountService"/>; a <see langword="null"/> protector or store makes connect unavailable.</summary>
    public FacebookPageAccountService(
        IChannelAccountStore accounts,
        IFacebookPageAccountStore? pages,
        IPageTokenProtector? protector,
        CallerAccessGuard guard,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _pages = pages;
        _protector = protector;
        _guard = guard;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ConnectFacebookPageAsync(
        RequestContext context,
        Guid channelAccountId,
        string pageId,
        string displayName,
        string pageAccessToken,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (_protector is null || _pages is null)
        {
            _logger.FacebookPageKeyUnavailable();
            return OpStatus.Unavailable;
        }

        string page = (pageId ?? string.Empty).Trim();
        string token = (pageAccessToken ?? string.Empty).Trim();
        if (!FacebookPageCredentials.IsValidToken(token))
        {
            return OpStatus.Invalid;
        }

        string name = string.Empty;
        bool hasName = !string.IsNullOrWhiteSpace(displayName);
        if (hasName && !FacebookPageCredentials.TryNormalizeDisplayName(displayName, out name))
        {
            return OpStatus.Invalid;
        }

        ChannelAccountRecord? existing;
        if (channelAccountId != Guid.Empty)
        {
            existing = await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
            if (existing is null || existing.Kind != ChannelKind.FacebookPage)
            {
                return OpStatus.NotFound;
            }

            if (page.Length != 0 && !string.Equals(page, existing.ExternalAccountUid, StringComparison.Ordinal))
            {
                return OpStatus.Invalid;
            }

            page = existing.ExternalAccountUid ?? string.Empty;
            if (!hasName)
            {
                name = existing.DisplayName;
            }
        }
        else
        {
            if (!FacebookPageCredentials.IsValidPageId(page) || !hasName)
            {
                return OpStatus.Invalid;
            }

            existing = await _accounts
                .FindChannelAccountByExternalUidAsync(context.OrganizationId, ChannelKind.FacebookPage, page, ct)
                .ConfigureAwait(false);
            if (existing is not null && existing.Kind != ChannelKind.FacebookPage)
            {
                existing = null;
            }
        }

        Guid accountId = existing?.Id ?? Guid.CreateVersion7();
        byte[] blob = _protector.Protect(context.OrganizationId, accountId, token);
        DateTimeOffset now = _time.GetUtcNow();
        ChannelAccountRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = accountId,
            Kind = ChannelKind.FacebookPage,
            DisplayName = name,
            ExternalAccountUid = page,
            State = ChannelAccountState.Active,
            StateReason = string.Empty,
            CreatedByMemberId = existing?.CreatedByMemberId ?? context.MemberId,
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
            LastConnectedAt = now,
            ManagerMemberId = existing?.ManagerMemberId,
        };

        FacebookPageChange change = await _pages
            .ConnectFacebookPageAsync(record, blob, context.MemberId, now, existing is not null, ct)
            .ConfigureAwait(false);
        if (change == FacebookPageChange.Conflict)
        {
            return OpStatus.Conflict;
        }

        if (change == FacebookPageChange.NotFound)
        {
            return OpStatus.NotFound;
        }

        _logger.ChannelAccountConnected(context.OrganizationId.Value, context.MemberId.Value, accountId);
        return OpStatus.Ok;
    }
}
