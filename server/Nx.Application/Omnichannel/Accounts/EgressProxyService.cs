// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Application.Omnichannel.Accounts;

/// <summary>
/// Egress proxies of an organization and their assignment to channel accounts. Permissions are re-checked here for every
/// operation; the organization always comes from the authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed class EgressProxyService : IEgressProxyService
{
    private static readonly TimeSpan s_checkLifetime = TimeSpan.FromMinutes(1);

    private readonly IEgressProxyStore _proxies;
    private readonly IChannelAccountStore _accounts;
    private readonly IProxyCredentialProtector? _protector;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly string _serverCountry;

    /// <summary>
    /// Initializes a new <see cref="EgressProxyService"/>; without a protector credentials cannot be saved.
    /// <paramref name="serverCountry"/> is the two letters of the server's country, empty when unknown.
    /// </summary>
    public EgressProxyService(
        IEgressProxyStore proxies,
        IChannelAccountStore accounts,
        IProxyCredentialProtector? protector,
        CallerAccessGuard guard,
        TimeProvider time,
        string serverCountry = "")
    {
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(serverCountry);
        _serverCountry = serverCountry;
        _proxies = proxies;
        _accounts = accounts;
        _protector = protector;
        _guard = guard;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<ListEgressProxiesResult> ListAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAccountManagerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ListEgressProxiesResult(gate, [], false, string.Empty);
        }

        IReadOnlyList<EgressProxyUsage> proxies = await _proxies.ListEgressProxiesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return new ListEgressProxiesResult(OpStatus.Ok, proxies, _protector is not null, _serverCountry);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpsertAsync(RequestContext context, UpsertEgressProxyCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        OpStatus gate = await this.RequireAccountManagerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        bool replaces = command.UserName.Length > 0 || command.Password.Length > 0;
        if (!EgressProxyRules.TryNormalizeName(command.Name, out string name)
            || command.Kind is not (EgressProxyKind.Http or EgressProxyKind.Socks5)
            || !EgressProxyRules.TryNormalizeHost(command.Host, out string host)
            || command.Port is < 1 or > 65535
            || (replaces && (command.RemoveCredentials || !EgressProxyRules.AreValidCredentials(command.Kind, command.UserName, command.Password))))
        {
            return OpStatus.Invalid;
        }

        EgressProxyRecord? existing = null;
        if (command.ProxyId != Guid.Empty)
        {
            existing = await _proxies.GetEgressProxyAsync(context.OrganizationId, command.ProxyId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                return OpStatus.NotFound;
            }
        }

        bool moved = existing is not null && (existing.Kind != command.Kind || existing.Host != host || existing.Port != command.Port);

        // A stored password is never sent to a new address: the administrator types it again or removes it.
        if (moved && existing!.EncryptedCredentials is not null && !replaces && !command.RemoveCredentials)
        {
            return OpStatus.Invalid;
        }

        if (replaces && _protector is null)
        {
            return OpStatus.Unavailable;
        }

        Guid id = existing?.Id ?? Guid.CreateVersion7();
        byte[]? credentials = replaces
            ? _protector!.Protect(context.OrganizationId, id, host, command.Port, command.UserName, command.Password)
            : command.RemoveCredentials ? null : existing?.EncryptedCredentials;
        bool reconnects = moved || replaces || (command.RemoveCredentials && existing?.EncryptedCredentials is not null);
        EgressProxyRecord proxy = new()
        {
            OrganizationId = context.OrganizationId,
            Id = id,
            Name = name,
            Kind = command.Kind,
            Host = host,
            Port = command.Port,
            EncryptedCredentials = credentials,
            Revision = existing is null ? 1 : existing.Revision + (reconnects ? 1 : 0),
        };

        EgressProxyChange change = existing is null
            ? await _proxies.CreateEgressProxyAsync(proxy, context.MemberId, _time.GetUtcNow(), ct).ConfigureAwait(false)
            : await _proxies.UpdateEgressProxyAsync(proxy, existing.Revision, context.MemberId, _time.GetUtcNow(), ct).ConfigureAwait(false);
        OpStatus status = ToStatus(change);
        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteAsync(RequestContext context, Guid proxyId, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAccountManagerAsync(context, ct).ConfigureAwait(false);
        return gate != OpStatus.Ok
            ? gate
            : ToStatus(await _proxies.DeleteEgressProxyAsync(context.OrganizationId, proxyId, context.MemberId, _time.GetUtcNow(), ct).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<OpStatus> AssignAsync(RequestContext context, Guid channelAccountId, Guid proxyId, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAccountManagerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        if (proxyId != Guid.Empty && !ChannelCapabilitiesTable.For(account.Kind).EgressProxy)
        {
            return OpStatus.Invalid;
        }

        return ToStatus(await _proxies
            .SetChannelAccountProxyAsync(context.OrganizationId, account.Id, proxyId == Guid.Empty ? null : proxyId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<OpStatus> CheckAsync(RequestContext context, Guid proxyId, CancellationToken ct = default)
    {
        OpStatus gate = await this.RequireAccountManagerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        // The connector of the first platform that takes a proxy runs the check; it needs no account.
        ChannelCapabilities? platform = null;
        foreach (ChannelCapabilities row in ChannelCapabilitiesTable.All)
        {
            if (row.EgressProxy)
            {
                platform = row;
                break;
            }
        }

        if (platform is null)
        {
            return OpStatus.Unavailable;
        }

        DateTimeOffset now = _time.GetUtcNow();
        ConnectorCommandRecord command = new()
        {
            OrganizationId = context.OrganizationId,
            Id = Guid.CreateVersion7(),
            ChannelKind = platform.Kind,
            Kind = ConnectorCommandKind.CheckProxy,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = context.MemberId,
            PayloadJson = JsonSerializer.Serialize(
                new EgressProxyCommandRequest(proxyId),
                ConnectorCommandJsonContext.Default.EgressProxyCommandRequest),
            CreatedAt = now,
            ExpiresAt = now.Add(s_checkLifetime),
        };
        return ToStatus(await _proxies.TryCreateProxyCheckAsync(command, proxyId, ct).ConfigureAwait(false));
    }

    private static OpStatus ToStatus(EgressProxyChange change) => change switch
    {
        EgressProxyChange.Applied or EgressProxyChange.Unchanged => OpStatus.Ok,
        EgressProxyChange.NotFound => OpStatus.NotFound,
        EgressProxyChange.Conflict or EgressProxyChange.LimitReached => OpStatus.Conflict,
        _ => OpStatus.Fault,
    };

    private Task<OpStatus> RequireAccountManagerAsync(RequestContext context, CancellationToken ct)
        => _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct);
}
