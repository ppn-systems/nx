// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Trust;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Configuration;

/// <summary>
/// The server the portal currently talks to: the configured default, or an address the user typed. Every address goes
/// through the shared <see cref="ServerEndpointNormalizer"/>, exactly like the Avalonia app's choose-server screen.
/// </summary>
public sealed class ServerSelection
{
    private const int MaxInputLength = 256;

    private static readonly Uri s_placeholder = new("wss://localhost/ws/");

    private readonly IServerChoiceStore _choices;
    private readonly string _pageHost;
    private readonly NormalizedServerEndpoint _configured;
    private readonly bool _hasConfigured;

    private bool _initialized;
    private Uri _current;
    private string _hostKey;

    /// <summary>Initializes a new <see cref="ServerSelection"/> starting at the configured server.</summary>
    /// <param name="options">Server configuration (the default server).</param>
    /// <param name="store">Browser store of the typed server.</param>
    /// <param name="pageHost">Host name the portal page is served from.</param>
    public ServerSelection(ServerOptions options, IServerChoiceStore store, string pageHost)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);

        _choices = store;
        _pageHost = pageHost ?? string.Empty;
        _hasConfigured = ServerEndpointNormalizer.TryNormalize(options.WebSocketUrl, out _configured);
        _current = _hasConfigured ? _configured.WebSocketUri : s_placeholder;
        _hostKey = _hasConfigured ? _configured.HostKey : string.Empty;
    }

    /// <summary>Gets the selected WebSocket endpoint.</summary>
    public Uri WebSocketUri => _current;

    /// <summary>Gets the lower-case <c>host:port</c> of the selected server (the key of every per-server store).</summary>
    public string HostKey => _hostKey;

    /// <summary>Gets the host shown to the user.</summary>
    public string DisplayHost => _hostKey;

    /// <summary>Gets a value indicating whether the selected server is the configured default.</summary>
    public bool IsConfiguredServer
        => _hasConfigured && string.Equals(_hostKey, _configured.HostKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether a default server is configured.</summary>
    public bool HasConfiguredServer => _hasConfigured;

    /// <summary>Gets a value indicating whether any server is selected (configured or chosen).</summary>
    public bool HasServer => _hostKey.Length > 0;

    /// <summary>Gets the text the choose-server form is prefilled with (empty when no server is selected).</summary>
    public string InputText => this.HasServer ? _current.ToString() : string.Empty;

    /// <summary>Applies the stored server (if it is still acceptable); safe to call repeatedly.</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        string? stored = await _choices.GetAsync().ConfigureAwait(false);
        if (stored is null)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        if (this.TryAccept(stored, out NormalizedServerEndpoint endpoint) == ServerChoiceResult.Accepted)
        {
            this.Apply(endpoint);
        }
        else
        {
            await _choices.ClearAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Validates, stores and selects the typed server address.</summary>
    /// <param name="input">Raw text typed by the user.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The outcome; the selection only changes on <see cref="ServerChoiceResult.Accepted"/>.</returns>
    public async Task<ServerChoiceResult> TryChooseAsync(string? input, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ServerChoiceResult result = this.TryAccept(input, out NormalizedServerEndpoint endpoint);
        if (result != ServerChoiceResult.Accepted)
        {
            return result;
        }

        this.Apply(endpoint);
        _initialized = true;

        // A refused write still selects the server for this page load.
        _ = await _choices.SaveAsync(endpoint.WebSocketUri.ToString()).ConfigureAwait(false);
        return ServerChoiceResult.Accepted;
    }

    /// <summary>Forgets the typed server and selects the configured one.</summary>
    public async Task ResetToConfiguredAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _choices.ClearAsync().ConfigureAwait(false);
        _initialized = true;
        _current = _hasConfigured ? _configured.WebSocketUri : s_placeholder;
        _hostKey = _hasConfigured ? _configured.HostKey : string.Empty;
    }

    private ServerChoiceResult TryAccept(string? input, out NormalizedServerEndpoint endpoint)
    {
        endpoint = default;
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxInputLength)
        {
            return ServerChoiceResult.Invalid;
        }

        if (!ServerEndpointNormalizer.TryNormalize(input, out endpoint))
        {
            return ServerChoiceResult.Invalid;
        }

        bool needsLoopbackPage = string.Equals(endpoint.WebSocketUri.Scheme, "ws", StringComparison.Ordinal);
        return needsLoopbackPage && !ServerOptions.IsLoopbackHost(_pageHost)
            ? ServerChoiceResult.InsecureTransport
            : ServerChoiceResult.Accepted;
    }

    private void Apply(NormalizedServerEndpoint endpoint)
    {
        _current = endpoint.WebSocketUri;
        _hostKey = endpoint.HostKey;
    }
}
