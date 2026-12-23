// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Http;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Resolves a proxy host and refuses internal addresses. Tests replace the lookup and the rule.</summary>
internal sealed class ZaloProxyResolver
{
    private static readonly TimeSpan s_lookupLimit = TimeSpan.FromSeconds(10);

    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _lookup;
    private readonly Func<IPAddress, bool> _isForbidden;

    public ZaloProxyResolver(Func<string, CancellationToken, Task<IPAddress[]>> lookup, Func<IPAddress, bool> isForbidden)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(isForbidden);
        _lookup = lookup;
        _isForbidden = isForbidden;
    }

    public static ZaloProxyResolver System { get; } = new(Dns.GetHostAddressesAsync, GuardedMediaDownloader.IsForbiddenAddress);

    /// <summary>
    /// The address to connect to, IPv4 first. Without one, <c>Forbidden</c> tells an internal address (any of the
    /// answers) from a name that does not resolve.
    /// </summary>
    public async Task<(IPAddress? Address, bool Forbidden)> ResolveAsync(string host, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await _lookup(host, ct).WaitAsync(s_lookupLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException or TimeoutException)
        {
            return (null, false);
        }

        IPAddress? chosen = null;
        foreach (IPAddress address in addresses)
        {
            if (_isForbidden(address))
            {
                return (null, true);
            }

            if (chosen is null || (chosen.AddressFamily != AddressFamily.InterNetwork && address.AddressFamily == AddressFamily.InterNetwork))
            {
                chosen = address;
            }
        }

        return (chosen, false);
    }
}
