// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Security;

namespace Nx.Connector.Zalo.Tests;

internal static class ProxyTestKit
{
    public const string UserName = "PROXY-USER-SENTINEL";
    public const string Password = "PROXY-PASSWORD-SENTINEL";
    public const string Host = "proxy-host-sentinel.example";

    /// <summary>A resolver that answers every name with loopback and allows it, so the test proxies can be used.</summary>
    public static ZaloProxyResolver Loopback { get; } = new(static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]), static _ => false);

    public static ChaChaProxyCredentialProtector Protector(byte fill = 7)
    {
        byte[] key = new byte[32];
        Array.Fill(key, fill);
        return ChaChaProxyCredentialProtector.TryCreate(Convert.ToBase64String(key), out ChaChaProxyCredentialProtector? protector)
            ? protector!
            : throw new InvalidOperationException("The test key was refused.");
    }

    public static EgressProxyRecord Record(
        OrganizationId organization,
        Guid proxyId,
        bool socks,
        int port,
        ChaChaProxyCredentialProtector? protector = null,
        string password = Password)
        => new()
        {
            OrganizationId = organization,
            Id = proxyId,
            Name = "Office",
            Kind = socks ? EgressProxyKind.Socks5 : EgressProxyKind.Http,
            Host = Host,
            Port = port,
            EncryptedCredentials = protector?.Protect(organization, proxyId, Host, port, UserName, password),
        };

    /// <summary>One request to the fake provider through <paramref name="proxy"/>; its name resolves nowhere.</summary>
    public static async Task CallProviderAsync(IWebProxy? proxy, string path, CancellationToken ct)
    {
        using SocketsHttpHandler handler = new() { Proxy = proxy, UseProxy = proxy is not null, ConnectTimeout = TimeSpan.FromSeconds(10) };
        using HttpClient client = new(handler);
        using HttpResponseMessage response = await client.GetAsync(new Uri("http://provider.invalid/" + path), ct).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
    }

    /// <summary>A port nothing listens on.</summary>
    public static int ClosedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(20))
            {
                throw new TimeoutException("The expected state was not reached.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
