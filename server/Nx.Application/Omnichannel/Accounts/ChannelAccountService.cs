// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Application.Omnichannel.Accounts;

/// <summary>
/// Channel account application service: QR login, account listing and disconnect/reconnect commands.
/// Permissions are re-checked here for every operation (defense in depth); the organization always comes from the
/// authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed class ChannelAccountService : IChannelAccountService
{
    /// <summary>Version of the terms-of-service warning the client shows before a QR login is started.</summary>
    public const int QrLoginWarningVersion = 4;

    private static readonly TimeSpan s_qrLoginLifetime = TimeSpan.FromMinutes(3);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IAccessTokenAccountStore _tokenAccounts;
    private readonly IEgressProxyStore _proxies;
    private readonly ChannelPollSettings _polls;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ChannelFriendAnswerSettings _friendAnswers;

    /// <summary>Initializes a new <see cref="ChannelAccountService"/>.</summary>
    public ChannelAccountService(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        CallerAccessGuard guard,
        TimeProvider time,
        ILogger logger,
        IAccessTokenAccountStore tokenAccounts,
        IEgressProxyStore proxies,
        ChannelPollSettings? polls = null,
        ChannelFriendAnswerSettings? friendAnswers = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(tokenAccounts);
        ArgumentNullException.ThrowIfNull(proxies);

        _accounts = accounts;
        _commands = commands;
        _tokenAccounts = tokenAccounts;
        _proxies = proxies;
        _polls = polls ?? ChannelPollSettings.Default;
        _friendAnswers = friendAnswers ?? ChannelFriendAnswerSettings.Default;
        _guard = guard;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<StartQrLoginResult> StartQrLoginAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, Guid proxyId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new StartQrLoginResult(gate, Guid.Empty);
        }

        if (channelAccountId == Guid.Empty)
        {
            if (!IsQrLinked(kind) || (proxyId != Guid.Empty && !ChannelCapabilitiesTable.For(kind).EgressProxy))
            {
                return new StartQrLoginResult(OpStatus.Invalid, Guid.Empty);
            }

            if (proxyId != Guid.Empty
                && await _proxies.GetEgressProxyAsync(context.OrganizationId, proxyId, ct).ConfigureAwait(false) is null)
            {
                return new StartQrLoginResult(OpStatus.NotFound, Guid.Empty);
            }
        }
        else
        {
            ChannelAccountRecord? target = await _accounts
                .GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct)
                .ConfigureAwait(false);
            if (target is null || target.Kind != kind || !IsQrLinked(target.Kind))
            {
                return new StartQrLoginResult(OpStatus.NotFound, Guid.Empty);
            }

            // An account that exists signs in through its own proxy; assigning another is its own operation.
            if (proxyId != Guid.Empty && proxyId != target.EgressProxyId)
            {
                return new StartQrLoginResult(OpStatus.Invalid, Guid.Empty);
            }

            proxyId = Guid.Empty;
        }

        // The wire packet carries no acknowledgement field: a start of a login is the acceptance of the warning the
        // client showed. The connector writes its result over the command, so the audit log keeps who, when and which version.
        DateTimeOffset now = _time.GetUtcNow();
        ConnectorCommandRecord command = await _commands.CreateAuditedConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = kind,
                ChannelAccountId = channelAccountId == Guid.Empty ? null : channelAccountId,
                Kind = ConnectorCommandKind.BeginLogin,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                PayloadJson = JsonSerializer.Serialize(
                    new BeginLoginRequest(QrLoginWarningVersion, proxyId == Guid.Empty ? null : proxyId),
                    ConnectorCommandJsonContext.Default.BeginLoginRequest),
                ExpiresAt = now.Add(s_qrLoginLifetime),
            },
            WarningAccepted(context, kind, channelAccountId, now),
            ct).ConfigureAwait(false);

        _logger.QrLoginRequested(context.OrganizationId.Value, context.MemberId.Value, command.Id, QrLoginWarningVersion);
        return new StartQrLoginResult(OpStatus.Ok, command.Id);
    }

    // Numbers and ids only: no name, no phone number, no text.
    private static AuditLogEntry WarningAccepted(RequestContext context, ChannelKind kind, Guid channelAccountId, DateTimeOffset now)
    {
        Guid? account = channelAccountId == Guid.Empty ? null : channelAccountId;
        string known = account is { } id ? $",\"channelAccountId\":\"{id:D}\"" : string.Empty;
        return AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.ChannelAccountWarningAccepted,
            now,
            detailJson: string.Create(CultureInfo.InvariantCulture, $"{{\"channelKind\":{(int)kind},\"warningVersion\":{QrLoginWarningVersion}{known}}}"),
            targetKind: account is null ? AuditTargetKind.None : AuditTargetKind.ChannelAccount,
            targetId: account);
    }

    private static bool IsQrLinked(ChannelKind kind)
        => Enum.IsDefined(kind) && ChannelCapabilitiesTable.For(kind).Linking == AccountLinking.QrLogin;

    /// <inheritdoc />
    public async Task<OpStatus> CancelQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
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
            // The reason, connection health, last connection time and proxy are for managers only; redact here so no caller path can skip it.
            ChannelAccountRecord[] redacted = new ChannelAccountRecord[accounts.Count];
            for (int i = 0; i < redacted.Length; i++)
            {
                redacted[i] = accounts[i] with { StateReason = string.Empty, LastConnectedAt = null, EgressProxyId = null, DownSince = null, UnservedSince = null };
            }

            accounts = redacted;
        }

        return new ListChannelAccountsResult(
            OpStatus.Ok,
            accounts,
            canManage,
            (_polls.ReadEnabled ? ChannelPollFeatures.Read : ChannelPollFeatures.None)
                | (_polls.ActionsEnabled ? ChannelPollFeatures.Act : ChannelPollFeatures.None),
            _friendAnswers.Enabled);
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
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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
            // soft-disable that wipes the token, and there is nothing to reconnect without a new token (the admin connects the account again).
            if (kind == ConnectorCommandKind.ReconnectAccount)
            {
                return OpStatus.Invalid;
            }

            AccessTokenAccountChange change = await _tokenAccounts
                .DisconnectAccessTokenAccountAsync(context.OrganizationId, account.Kind, account.Id, context.MemberId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            if (change == AccessTokenAccountChange.NotFound)
            {
                return OpStatus.NotFound;
            }

            if (change == AccessTokenAccountChange.Applied)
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
