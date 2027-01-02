// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Satellites.Runtime;
using Nx.Connector.Zalo.Proxies;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>A logged-in session with its proxy, or the reason why only a new QR login can help.</summary>
internal sealed record ZaloBootstrapResult(ZaloSession? Session, ZaloEgressProxy? Proxy, string? TerminalReason);

/// <summary>
/// Turns the stored material of one account into a logged-in session: load, log in once, persist what the login
/// refreshed. A passing fault is thrown to the caller, which restarts later; nothing here retries a login.
/// </summary>
internal sealed class ZaloSessionBootstrap
{
    private const int ThrottledCode = 429;

    // Zalo.Net's code for an answer that carries no error_code.
    private const int NoAnswerCode = -1;

    private readonly ZaloRuntimeServices _services;
    private readonly OrganizationId _organizationId;
    private readonly Guid _channelAccountId;

    public ZaloSessionBootstrap(ZaloRuntimeServices services, OrganizationId organizationId, Guid channelAccountId)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _organizationId = organizationId;
        _channelAccountId = channelAccountId;
    }

    /// <summary>
    /// Whether the provider refused the session itself. Zalo.Net gives a refusal its provider error code; a failed
    /// HTTP status or an unreadable answer has none (or -1), and a throttle is not a refusal.
    /// </summary>
    public static bool IsRefusedLogin(Exception exception)
        => exception is ZaloApiException { Code: { } code } && code is not (ThrottledCode or NoAnswerCode);

    /// <param name="proxyRead">Told which proxy, at which revision, this login is about to use.</param>
    /// <param name="ct">Cancels the login.</param>
    /// <exception cref="ZaloProxyUnavailableException">The assigned proxy cannot be used; no connection was made without it.</exception>
    public async Task<ZaloBootstrapResult> RunAsync(Action<EgressProxyBinding> proxyRead, CancellationToken ct)
    {
        byte[]? blob = await _services.Accounts.GetSessionMaterialAsync(_organizationId, _channelAccountId, ct).ConfigureAwait(false);
        if (blob is null)
        {
            return Terminal("session_unreadable");
        }

        ZaloSessionMaterial material;
        try
        {
            material = _services.Protector.Unprotect(_organizationId, _channelAccountId, blob);
        }
        catch (SessionMaterialUnreadableException)
        {
            return Terminal("session_unreadable");
        }

        ZaloEgressProxy? proxy = await this.OpenProxyAsync(proxyRead, ct).ConfigureAwait(false);
        ZaloSession session;
        try
        {
            session = await ProviderCall.ReadAsync(
                _services.CallTimeout,
                _services.Time,
                call => _services.SessionApi.LoginWithSessionAsync(material, proxy, call),
                ct).ConfigureAwait(false);
        }
        catch (ZaloApiException ex) when (IsRefusedLogin(ex))
        {
            proxy?.Dispose();
            return Terminal("session_expired");
        }
        catch (Exception ex) when (proxy is not null && !ct.IsCancellationRequested
            && (ex is ProviderCallTimedOutException || ZaloProxyUnavailableException.IsTransportFailure(ex)))
        {
            _services.Logger.ProxyConnectFailed(ErrorDescription.Of(ex), _channelAccountId);
            proxy.Dispose();
            throw new ZaloProxyUnavailableException();
        }
        catch
        {
            proxy?.Dispose();
            throw;
        }

        await this.PersistRefreshedMaterialAsync(material, session.Material, ct).ConfigureAwait(false);
        return new ZaloBootstrapResult(session, proxy, null);
    }

    // An account without a row, or with a proxy this process cannot open, must not reach the provider directly.
    private async Task<ZaloEgressProxy?> OpenProxyAsync(Action<EgressProxyBinding> proxyRead, CancellationToken ct)
    {
        ChannelAccountRecord account = await _services.Accounts
            .GetChannelAccountAsync(_organizationId, _channelAccountId, ct)
            .ConfigureAwait(false) ?? throw new ZaloProxyUnavailableException();
        if (account.EgressProxyId is not { } proxyId)
        {
            proxyRead(default);
            return null;
        }

        if (_services.Proxies is not { } proxies)
        {
            throw new ZaloProxyUnavailableException();
        }

        // Recorded before the open: a proxy that cannot be opened is retried as soon as it is changed.
        proxyRead(new EgressProxyBinding(proxyId, await proxies.GetRevisionAsync(_organizationId, proxyId, ct).ConfigureAwait(false)));
        return await proxies.OpenAsync(_organizationId, proxyId, ct).ConfigureAwait(false);
    }

    private static ZaloBootstrapResult Terminal(string reason) => new(null, null, reason);

    private async Task PersistRefreshedMaterialAsync(ZaloSessionMaterial before, ZaloSessionMaterial after, CancellationToken ct)
    {
        if (string.Equals(before.SecretKey, after.SecretKey, StringComparison.Ordinal))
        {
            return;
        }

        ChannelAccountRecord? account = await _services.Accounts
            .GetChannelAccountAsync(_organizationId, _channelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return;
        }

        byte[] blob = _services.Protector.Protect(_organizationId, _channelAccountId, after);
        await _services.Accounts
            .SaveSessionMaterialAsync(_organizationId, _channelAccountId, blob, after.Uid, account.DisplayName, ct)
            .ConfigureAwait(false);
    }
}
