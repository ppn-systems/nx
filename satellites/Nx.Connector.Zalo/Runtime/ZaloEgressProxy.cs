// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Proxies;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>An assigned proxy cannot be used. The message names no address and no credential.</summary>
internal sealed class ZaloProxyUnavailableException : Exception
{
    public const string Reason = "proxy_unavailable";

    public ZaloProxyUnavailableException()
        : base("The assigned egress proxy is not usable.")
    {
    }

    /// <summary>
    /// Whether a request failed before the proxy opened a way to the provider, so that nothing of it was delivered.
    /// Only meaningful for a call that went through a proxy.
    /// </summary>
    public static bool IsTunnelNeverOpened(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError or HttpRequestError.ConnectionError })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a failure is of the connection, so that with a proxy it is the proxy that has to be looked at. An answer
    /// of the provider (a status or an error code) is not.
    /// </summary>
    public static bool IsTransportFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            // A refused CONNECT carries the proxy's status (407, 403, 502), so it is told apart by its error, not its status.
            if (current is SocketException or WebSocketException
                or HttpRequestException { StatusCode: null }
                or HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError })
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// The one proxy object of an account runtime or a sign-in. It resolves the proxy's host itself, refuses internal
/// addresses and hands out only an address it has checked, so a later DNS answer cannot point it inside.
/// </summary>
/// <remarks>
/// It never answers "no proxy": <see cref="SocketsHttpHandler"/> connects directly when <see cref="GetProxy"/> throws or
/// returns <see langword="null"/>, or when <see cref="IsBypassed"/> is true. Once unusable it hands out an address
/// nothing listens on.
/// </remarks>
internal sealed class ZaloEgressProxy : IWebProxy, IDisposable
{
    /// <summary>How often the host is resolved again.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(2);

    // Port 0 cannot be connected to.
    private static readonly Uri s_unreachable = new("http://127.0.0.1:0");

    private readonly string _scheme;
    private readonly string _host;
    private readonly int _port;
    private readonly NetworkCredential? _credential;
    private readonly ZaloProxyResolver _resolver;
    private readonly CancellationTokenSource _lost = new();
    private readonly CancellationTokenSource _disposed = new();
    private readonly CancellationToken _lostToken;
    private volatile Uri? _address;
    private int _isDisposed;

    private ZaloEgressProxy(EgressProxyKind kind, string host, int port, NetworkCredential? credential, ZaloProxyResolver resolver, IPAddress address)
    {
        _scheme = kind == EgressProxyKind.Socks5 ? "socks5" : "http";
        _host = host;
        _port = port;
        _credential = credential;
        _resolver = resolver;
        this.Kind = kind;
        _lostToken = _lost.Token;
        _address = this.ToUri(address);
    }

    public EgressProxyKind Kind { get; }

    public NetworkCredential? Credential => _credential;

    /// <summary>The checked address in use, or <see langword="null"/> once the proxy is unusable.</summary>
    public Uri? Address => _address;

    /// <summary>Cancelled when a later resolution answers an internal address, or two in a row answer none.</summary>
    public CancellationToken Lost => _lostToken;

    public ICredentials? Credentials
    {
        get => _address is null ? null : _credential;
        set => throw new NotSupportedException();
    }

    /// <summary>Resolves and checks the host once, then keeps doing so until disposed.</summary>
    /// <exception cref="ZaloProxyUnavailableException">The host does not resolve, or to an internal address.</exception>
    public static async Task<ZaloEgressProxy> OpenAsync(
        EgressProxyKind kind,
        string host,
        int port,
        NetworkCredential? credential,
        ZaloProxyResolver resolver,
        TimeProvider time,
        CancellationToken ct)
    {
        (IPAddress? address, _) = await resolver.ResolveAsync(host, ct).ConfigureAwait(false);
        if (address is null)
        {
            throw new ZaloProxyUnavailableException();
        }

        // Ownership moves to the caller, which disposes it with its runtime or sign-in.
#pragma warning disable CA2000
        ZaloEgressProxy proxy = new(kind, host, port, credential, resolver, address);
#pragma warning restore CA2000
        _ = proxy.RefreshAsync(time, proxy._disposed.Token);
        return proxy;
    }

    public Uri GetProxy(Uri destination) => _address ?? s_unreachable;

    public bool IsBypassed(Uri host) => false;

    public void Dispose()
    {
        // The address stays: a request still in flight keeps using the proxy instead of going direct.
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
        {
            _disposed.Cancel();
            _disposed.Dispose();
            _lost.Dispose();
        }
    }

    private Uri ToUri(IPAddress address) => new UriBuilder(_scheme, address.ToString(), _port).Uri;

    private async Task RefreshAsync(TimeProvider time, CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(RefreshInterval, time);
            int unanswered = 0;
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                (IPAddress? address, bool forbidden) = await _resolver.ResolveAsync(_host, ct).ConfigureAwait(false);
                if (address is not null)
                {
                    unanswered = 0;
                    _address = this.ToUri(address);
                }
                else if (forbidden || ++unanswered >= 2)
                {
                    // One failed lookup keeps the address already checked; an internal one never waits.
                    _address = null;
                    await _lost.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Disposed.
        }
    }
}
