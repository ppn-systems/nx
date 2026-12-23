// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Proxies;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>
/// Opens a tunnel to the provider through a proxy and closes it again: no account, no session and no request to the
/// provider. Written out here because <c>HttpClient</c> does not tell refused credentials from an unreachable target
/// for SOCKS5.
/// </summary>
internal static class ZaloProxyProbe
{
    /// <summary>The provider host a sign-in starts at.</summary>
    public const string ProviderHost = "id.zalo.me";

    private const int ProviderPort = 443;
    private const int MaxStatusLine = 1024;

    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(10);

    public static async Task<EgressProxyCheckOutcome> RunAsync(EgressProxyKind kind, Uri proxy, NetworkCredential? credential, CancellationToken ct)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(s_limit);
        bool answered = false;
        try
        {
            using TcpClient client = new();
            await client.ConnectAsync(proxy.DnsSafeHost, proxy.Port, limit.Token).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            await using (stream.ConfigureAwait(false))
            {
                return kind == EgressProxyKind.Socks5
                    ? await Socks5Async(stream, credential, () => answered = true, limit.Token).ConfigureAwait(false)
                    : await HttpAsync(stream, credential, () => answered = true, limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is SocketException or IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // A proxy that spoke and then went quiet on the tunnel could not reach the provider.
            return answered ? EgressProxyCheckOutcome.ProviderUnreachable : EgressProxyCheckOutcome.Unreachable;
        }
    }

    private static async Task<EgressProxyCheckOutcome> HttpAsync(NetworkStream stream, NetworkCredential? credential, Action sent, CancellationToken ct)
    {
        string authorization = credential is null
            ? string.Empty
            : string.Concat("Proxy-Authorization: Basic ", Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Concat(credential.UserName, ":", credential.Password))), "\r\n");
        string request = $"CONNECT {ProviderHost}:{ProviderPort} HTTP/1.1\r\nHost: {ProviderHost}:{ProviderPort}\r\n{authorization}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), ct).ConfigureAwait(false);

        byte[] line = new byte[MaxStatusLine];
        int length = 0;
        while (length < line.Length && (length == 0 || line[length - 1] != (byte)'\n'))
        {
            await stream.ReadExactlyAsync(line.AsMemory(length, 1), ct).ConfigureAwait(false);
            length++;
        }

        string[] parts = Encoding.ASCII.GetString(line, 0, length).Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[0].StartsWith("HTTP/", StringComparison.Ordinal))
        {
            return EgressProxyCheckOutcome.Unreachable;
        }

        sent();
        return parts[1].Trim() switch
        {
            "200" => EgressProxyCheckOutcome.Works,
            "407" => EgressProxyCheckOutcome.CredentialsRefused,
            _ => EgressProxyCheckOutcome.ProviderUnreachable,
        };
    }

    private static async Task<EgressProxyCheckOutcome> Socks5Async(NetworkStream stream, NetworkCredential? credential, Action sent, CancellationToken ct)
    {
        byte[] greeting = credential is null ? [5, 1, 0] : [5, 2, 0, 2];
        await stream.WriteAsync(greeting, ct).ConfigureAwait(false);
        byte[] reply = new byte[2];
        await stream.ReadExactlyAsync(reply, ct).ConfigureAwait(false);
        if (reply[0] != 5)
        {
            return EgressProxyCheckOutcome.Unreachable;
        }

        if (reply[1] == 2 && credential is not null)
        {
            byte[] user = Encoding.UTF8.GetBytes(credential.UserName);
            byte[] password = Encoding.UTF8.GetBytes(credential.Password);
            byte[] login = [1, (byte)user.Length, .. user, (byte)password.Length, .. password];
            await stream.WriteAsync(login, ct).ConfigureAwait(false);
            await stream.ReadExactlyAsync(reply, ct).ConfigureAwait(false);
            if (reply[1] != 0)
            {
                return EgressProxyCheckOutcome.CredentialsRefused;
            }
        }
        else if (reply[1] != 0)
        {
            // No method both sides accept: the proxy wants credentials it was not given, or others.
            return EgressProxyCheckOutcome.CredentialsRefused;
        }

        byte[] host = Encoding.ASCII.GetBytes(ProviderHost);
        byte[] port = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(port, ProviderPort);
        byte[] connect = [5, 1, 0, 3, (byte)host.Length, .. host, .. port];
        await stream.WriteAsync(connect, ct).ConfigureAwait(false);
        sent();
        await stream.ReadExactlyAsync(reply, ct).ConfigureAwait(false);
        return reply[1] == 0 ? EgressProxyCheckOutcome.Works : EgressProxyCheckOutcome.ProviderUnreachable;
    }
}
