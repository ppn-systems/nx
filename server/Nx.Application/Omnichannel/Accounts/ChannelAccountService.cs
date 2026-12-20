// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
/// Channel account application service: Zalo QR login, account listing and disconnect/reconnect commands.
/// Permissions are re-checked here for every operation (defense in depth); the organization always comes from the
/// authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed class ChannelAccountService : IChannelAccountService
{
    /// <summary>Version of the Zalo personal-account ToS warning the client shows before a QR login is started.</summary>
    public const int ZaloTosWarningVersion = 1;

    private static readonly TimeSpan s_qrLoginLifetime = TimeSpan.FromMinutes(3);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IFacebookPageAccountStore? _facebookPages;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ChannelAccountService"/>.</summary>
    public ChannelAccountService(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        CallerAccessGuard guard,
        TimeProvider time,
        ILogger logger,
        IFacebookPageAccountStore? facebookPages = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _commands = commands;
        _facebookPages = facebookPages;
        _guard = guard;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<StartZaloQrLoginResult> StartZaloQrLoginAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new StartZaloQrLoginResult(gate, Guid.Empty);
        }

        ChannelAccountRecord? target = null;
        if (channelAccountId != Guid.Empty)
        {
            target = await _accounts
                .GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct)
                .ConfigureAwait(false);
            if (target is null || ChannelCapabilitiesTable.For(target.Kind).Linking != AccountLinking.QrLogin)
            {
                return new StartZaloQrLoginResult(OpStatus.NotFound, Guid.Empty);
            }
        }

        ChannelKind? qrKind = target?.Kind ?? QrLoginKind();
        if (qrKind is null)
        {
            return new StartZaloQrLoginResult(OpStatus.Invalid, Guid.Empty);
        }

        // The wire packet carries no acknowledgement field, so the server records "an admin started a login
        // after the client showed warning version N" on the command row.
        ConnectorCommandRecord command = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = qrKind.Value,
                ChannelAccountId = channelAccountId == Guid.Empty ? null : channelAccountId,
                Kind = ConnectorCommandKind.BeginLogin,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = string.Concat("{\"tosWarningVersion\":", ZaloTosWarningVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "}"),
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);

        _logger.ZaloQrLoginRequested(context.OrganizationId.Value, context.MemberId.Value, command.Id, ZaloTosWarningVersion);
        return new StartZaloQrLoginResult(OpStatus.Ok, command.Id);
    }

    private static ChannelKind? QrLoginKind()
        => SelectQrLoginKind(Enum.GetValues<ChannelKind>(), ChannelCapabilitiesTable.For);

    /// <summary>Returns the one defined kind linked by QR login; zero or several candidates fail closed with <see langword="null"/>.</summary>
    internal static ChannelKind? SelectQrLoginKind(IEnumerable<ChannelKind> candidates, Func<ChannelKind, ChannelCapabilities> lookup)
    {
        ChannelKind? found = null;
        foreach (ChannelKind candidate in candidates)
        {
            if (!Enum.IsDefined(candidate) || lookup(candidate).Linking != AccountLinking.QrLogin)
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = candidate;
        }

        return found;
    }

    /// <inheritdoc />
    public async Task<OpStatus> CancelZaloQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ConnectorCommandRecord? login = loginId == Guid.Empty
            ? null
            : await _commands.GetConnectorCommandAsync(context.OrganizationId, loginId, ct).ConfigureAwait(false);
        if (login is null
            || login.Kind != ConnectorCommandKind.BeginLogin
            || login.RequestedByMemberId != context.MemberId)
        {
            return OpStatus.NotFound;
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = login.ChannelKind,
                Kind = ConnectorCommandKind.CancelLogin,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ListChannelAccountsResult(gate, [], false);
        }

        bool canManage = context.Permissions.HasPermission(Permissions.OmnichannelChannelAccountManage);
        IReadOnlyList<ChannelAccountRecord> accounts = await _accounts
            .ListChannelAccountsAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);
        if (!canManage)
        {
            // The reason and last connection time are for managers only; redact here so no caller path can skip it.
            ChannelAccountRecord[] redacted = new ChannelAccountRecord[accounts.Count];
            for (int i = 0; i < redacted.Length; i++)
            {
                redacted[i] = accounts[i] with { StateReason = string.Empty, LastConnectedAt = null };
            }

            accounts = redacted;
        }

        return new ListChannelAccountsResult(OpStatus.Ok, accounts, canManage);
    }

    /// <inheritdoc />
    public Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => this.ChangeAccountAsync(context, channelAccountId, ConnectorCommandKind.DisconnectAccount, ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => this.ChangeAccountAsync(context, channelAccountId, ConnectorCommandKind.ReconnectAccount, ct);

    private async Task<OpStatus> ChangeAccountAsync(
        RequestContext context,
        Guid channelAccountId,
        ConnectorCommandKind kind,
        CancellationToken ct)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        if (ChannelCapabilitiesTable.For(account.Kind).Linking == AccountLinking.AccessToken)
        {
            // Token-linked accounts have no connector session, so no connector claims their commands: disconnect is a direct
            // soft-disable that wipes the token, and there is nothing to reconnect without a new token (the admin connects the Page again).
            if (kind == ConnectorCommandKind.ReconnectAccount)
            {
                return OpStatus.Invalid;
            }

            if (_facebookPages is null)
            {
                return OpStatus.Unavailable;
            }

            FacebookPageChange change = await _facebookPages
                .DisconnectFacebookPageAsync(context.OrganizationId, account.Id, context.MemberId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            if (change == FacebookPageChange.NotFound)
            {
                return OpStatus.NotFound;
            }

            if (change == FacebookPageChange.Applied)
            {
                _logger.ChannelAccountDisconnected(context.OrganizationId.Value, context.MemberId.Value, account.Id);
            }

            return OpStatus.Ok;
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = kind,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }
}
