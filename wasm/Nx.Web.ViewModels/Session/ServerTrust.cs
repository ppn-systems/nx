// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Server;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Decides which server X25519 key the portal connects with. A configured key wins for the configured server only
/// (no probe, no store read); every other server takes the stored-key / confirmation path.
/// Otherwise a key the user confirmed earlier is reused; a changed server key is a hard mismatch that never prompts,
/// and only an explicit <see cref="ForgetAsync"/> leads to a fresh confirmation. The real connection is always pinned.
/// </summary>
public sealed class ServerTrust
{
    private readonly ServerOptions _options;
    private readonly ServerSelection _selection;
    private readonly IServerKeyStore _store;
    private readonly IServerKeyProbe _probe;

    private bool _hasStoredKey;

    /// <summary>Initializes a new <see cref="ServerTrust"/>.</summary>
    /// <param name="options">Server configuration.</param>
    /// <param name="selection">The server the portal currently talks to.</param>
    /// <param name="store">Browser store of confirmed keys.</param>
    /// <param name="probe">Observation-only key probe.</param>
    /// <param name="time">Time source (reserved for future expiry rules).</param>
    public ServerTrust(ServerOptions options, ServerSelection selection, IServerKeyStore store, IServerKeyProbe probe, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(time);

        _options = options;
        _selection = selection;
        _store = store;
        _probe = probe;
    }

    /// <summary>Gets the current trust state.</summary>
    public ServerTrustState State { get; private set; } = ServerTrustState.Unreachable;

    /// <summary>Gets the key the connection must be pinned to; empty until <see cref="State"/> is <see cref="ServerTrustState.Pinned"/>.</summary>
    public string EffectiveKeyHex { get; private set; } = string.Empty;

    /// <summary>Gets the key awaiting user confirmation.</summary>
    public string PendingKeyHex { get; private set; } = string.Empty;

    /// <summary>Gets the grouped fingerprint of <see cref="PendingKeyHex"/>, identical to the app's verification code.</summary>
    public string Fingerprint => ServerKeyFingerprint.Format(this.PendingKeyHex);

    /// <summary>Gets the server selection this trust decision follows.</summary>
    public ServerSelection Selection => _selection;

    /// <summary>Gets the clean host name for display (default ports stripped).</summary>
    public string DisplayHost
    {
        get
        {
            string key = _selection.DisplayHost;
            if (key.EndsWith(":443", StringComparison.Ordinal))
            {
                return key[..^4];
            }

            return key.EndsWith(":80", StringComparison.Ordinal) ? key[..^3] : key;
        }
    }

    /// <summary>Gets a value indicating whether the key comes from configuration.</summary>
    public bool UsesConfiguredKey { get; private set; }

    /// <summary>Gets a value indicating whether the portal runs without a configured key (the UI shows a warning).</summary>
    public bool WarnsAboutMissingKey { get; private set; }

    /// <summary>Gets a value indicating whether browser storage refused the confirmed key (pinned for this page load only).</summary>
    public bool NotRemembered { get; private set; }

    /// <summary>Resolves the effective key, probing the server when no configured key exists.</summary>
    public async Task ResolveAsync(CancellationToken ct = default)
    {
        await _selection.InitializeAsync(ct).ConfigureAwait(false);
        this.EffectiveKeyHex = string.Empty;
        this.PendingKeyHex = string.Empty;
        this.NotRemembered = false;
        _hasStoredKey = false;

        if (_options.HasConfiguredKey && _selection.IsConfiguredServer)
        {
            this.UsesConfiguredKey = true;
            this.WarnsAboutMissingKey = false;
            this.EffectiveKeyHex = _options.PublicKeyHex.Trim();
            this.State = ServerTrustState.Pinned;
            return;
        }

        this.UsesConfiguredKey = false;
        this.WarnsAboutMissingKey = true;

        Uri uri = _selection.WebSocketUri;
        string serverKey = _selection.HostKey;
        string? stored = await _store.GetAsync(serverKey).ConfigureAwait(false);
        if (SocketKey.IsValid(stored))
        {
            string storedKey = stored!.Trim();
            _hasStoredKey = true;
            ServerKeyProbeResult pinned = await this.ProbeAsync(uri, storedKey, ct).ConfigureAwait(false);
            if (pinned.Status == ServerProbeStatus.HostKeyMismatch)
            {
                this.State = ServerTrustState.Mismatch;
                return;
            }

            // Trusted, a network failure or a protocol mismatch: the stored key stays and the normal connect path
            // reports offline / update-required. A network failure is never a key change.
            this.EffectiveKeyHex = storedKey;
            this.State = ServerTrustState.Pinned;
            return;
        }

        ServerKeyProbeResult observed = await this.ProbeAsync(uri, null, ct).ConfigureAwait(false);
        if (observed.Status == ServerProbeStatus.TofuConfirmationRequired && SocketKey.IsValid(observed.ServerPublicKeyHex))
        {
            this.PendingKeyHex = observed.ServerPublicKeyHex.Trim();
            this.State = ServerTrustState.ConfirmationRequired;
            return;
        }

        this.State = ServerTrustState.Unreachable;
    }

    /// <summary>Stores the pending key and pins it. Only valid from <see cref="ServerTrustState.ConfirmationRequired"/>.</summary>
    public async Task ConfirmAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (this.State != ServerTrustState.ConfirmationRequired || this.PendingKeyHex.Length == 0)
        {
            return;
        }

        string key = this.PendingKeyHex;
        bool saved = await _store.SaveAsync(_selection.HostKey, key).ConfigureAwait(false);
        _hasStoredKey = saved;
        this.NotRemembered = !saved;
        this.EffectiveKeyHex = key;
        this.PendingKeyHex = string.Empty;
        this.State = ServerTrustState.Pinned;
    }

    /// <summary>Declines the pending key: nothing is stored and nothing connects.</summary>
    public void Decline()
    {
        if (this.State != ServerTrustState.ConfirmationRequired)
        {
            return;
        }

        this.PendingKeyHex = string.Empty;
        this.State = ServerTrustState.Declined;
    }

    /// <summary>
    /// Forgets the stored key and resolves again (a fresh confirmation). The only path from
    /// <see cref="ServerTrustState.Mismatch"/> to a prompt; not allowed for a configured key.
    /// </summary>
    public async Task ForgetAsync(CancellationToken ct = default)
    {
        if (this.UsesConfiguredKey)
        {
            return;
        }

        bool allowed = this.State == ServerTrustState.Mismatch
            || (this.State == ServerTrustState.Pinned && _hasStoredKey);
        if (!allowed)
        {
            return;
        }

        await _store.ForgetAsync(_selection.HostKey).ConfigureAwait(false);
        await this.ResolveAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Returns to the unresolved state (used when the selected server changes).</summary>
    public Task ResetAsync()
    {
        this.EffectiveKeyHex = string.Empty;
        this.PendingKeyHex = string.Empty;
        this.NotRemembered = false;
        this.UsesConfiguredKey = false;
        this.WarnsAboutMissingKey = false;
        _hasStoredKey = false;
        this.State = ServerTrustState.Unreachable;
        return Task.CompletedTask;
    }

    // A connection that drops during the handshake cancels it without <paramref name="ct"/> asking: a network failure.
    private async Task<ServerKeyProbeResult> ProbeAsync(Uri uri, string? pinnedKey, CancellationToken ct)
    {
        try
        {
            return await _probe.ProbeAsync(uri, pinnedKey, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ServerKeyProbeResult(ServerProbeStatus.NetworkError, string.Empty, _selection.HostKey);
        }
    }

    private static class SocketKey
    {
        internal static bool IsValid(string? hex)
        {
            if (hex is null)
            {
                return false;
            }

            string trimmed = hex.Trim();
            if (trimmed.Length != 64)
            {
                return false;
            }

            foreach (char c in trimmed)
            {
                if (!(c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F')))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
