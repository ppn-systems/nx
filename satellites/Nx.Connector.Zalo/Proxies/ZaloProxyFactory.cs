// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Connector.Zalo.Proxies;

/// <summary>Turns a stored egress proxy into the object the provider calls go through, or says why it cannot.</summary>
internal sealed class ZaloProxyFactory
{
    private readonly IEgressProxyStore _store;
    private readonly IProxyCredentialProtector? _protector;
    private readonly TimeProvider _time;
    private readonly ZaloProxyResolver _resolver;

    /// <param name="store">Stored proxies.</param>
    /// <param name="protector">Reads stored credentials; <see langword="null"/> without <c>NX_CHANNEL_PROXY_KEY</c>.</param>
    /// <param name="time">Clock of the address refresh.</param>
    /// <param name="resolver">Lookup and address rule; the system ones when <see langword="null"/>.</param>
    public ZaloProxyFactory(IEgressProxyStore store, IProxyCredentialProtector? protector, TimeProvider time, ZaloProxyResolver? resolver = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        _store = store;
        _protector = protector;
        _time = time;
        _resolver = resolver ?? ZaloProxyResolver.System;
    }

    /// <summary>Opens the proxy of one assignment. The caller disposes it.</summary>
    /// <exception cref="ZaloProxyUnavailableException">Missing, unreadable, internal or unresolvable.</exception>
    public async Task<ZaloEgressProxy> OpenAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct)
    {
        EgressProxyRecord record = await _store.GetEgressProxyAsync(organizationId, proxyId, ct).ConfigureAwait(false)
            ?? throw new ZaloProxyUnavailableException();
        return this.TryReadCredential(record, out NetworkCredential? credential)
            ? await ZaloEgressProxy.OpenAsync(record.Kind, record.Host, record.Port, credential, _resolver, _time, ct).ConfigureAwait(false)
            : throw new ZaloProxyUnavailableException();
    }

    /// <summary>
    /// Checks one proxy against the provider and stores the outcome for the revision that was checked; returns
    /// <see langword="false"/> when the proxy no longer exists.
    /// </summary>
    public async Task<bool> CheckAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct)
    {
        EgressProxyRecord? record = await _store.GetEgressProxyAsync(organizationId, proxyId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        EgressProxyCheckOutcome outcome;
        if (!this.TryReadCredential(record, out NetworkCredential? credential))
        {
            outcome = EgressProxyCheckOutcome.CredentialsRefused;
        }
        else
        {
            (IPAddress? address, bool forbidden) = await _resolver.ResolveAsync(record.Host, ct).ConfigureAwait(false);
            outcome = address is null
                ? forbidden ? EgressProxyCheckOutcome.AddressNotAllowed : EgressProxyCheckOutcome.Unreachable
                : await ZaloProxyProbe.RunAsync(record.Kind, new UriBuilder("tcp", address.ToString(), record.Port).Uri, credential, ct).ConfigureAwait(false);
        }

        await _store.SaveProxyCheckAsync(organizationId, proxyId, record.Revision, outcome, _time.GetUtcNow(), ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>The revision of a proxy, or <c>0</c> when it does not exist.</summary>
    public async Task<int> GetRevisionAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct)
        => (await _store.GetEgressProxyAsync(organizationId, proxyId, ct).ConfigureAwait(false))?.Revision ?? 0;

    private bool TryReadCredential(EgressProxyRecord record, out NetworkCredential? credential)
    {
        credential = null;
        if (record.EncryptedCredentials is not { } blob)
        {
            return true;
        }

        if (_protector is null
            || !_protector.TryUnprotect(record.OrganizationId, record.Id, record.Host, record.Port, blob, out string? userName, out string? password))
        {
            return false;
        }

        credential = new NetworkCredential(userName, password);
        return true;
    }
}
