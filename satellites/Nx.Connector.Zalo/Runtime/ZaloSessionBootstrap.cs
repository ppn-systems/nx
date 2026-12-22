// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>A logged-in session with its proxy, or the reason why only a new QR login can help.</summary>
internal sealed record ZaloBootstrapResult(ZaloSession? Session, IWebProxy? Proxy, string? TerminalReason);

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

    public async Task<ZaloBootstrapResult> RunAsync(CancellationToken ct)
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

        ChannelAccountRecord? account = await _services.Accounts
            .GetChannelAccountAsync(_organizationId, _channelAccountId, ct)
            .ConfigureAwait(false);
        IWebProxy? proxy = account?.ProxyUrl is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            ? new WebProxy(uri)
            : null;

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
            return Terminal("session_expired");
        }

        await this.PersistRefreshedMaterialAsync(material, session.Material, ct).ConfigureAwait(false);
        return new ZaloBootstrapResult(session, proxy, null);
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
