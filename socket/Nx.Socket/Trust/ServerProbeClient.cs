// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Exceptions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Common.Wire;
using Nx.Socket.Connection;

namespace Nx.Socket.Trust;

/// <summary>
/// Probes a Nalix WebSocket server directly: uses pinned <c>AllowTofu = false</c> for known hosts,
/// or temporary <c>AllowTofu = true</c> (<c>PersistTofuKey = false</c>) for unknown hosts so the UI can display
/// an SSH-style fingerprint confirmation modal before pinning.
/// </summary>
public static class ServerProbeClient
{
    /// <summary>Probes <paramref name="rawEndpoint"/> against optional <paramref name="pinnedPublicKeyHex"/>.</summary>
    public static async Task<ServerProbeOutcome> ProbeAsync(
        string rawEndpoint,
        string? pinnedPublicKeyHex = null,
        ClientPlatform platform = ClientPlatform.Unknown,
        string build = ClientBuildInfo.Version,
        CancellationToken ct = default)
    {
        if (!ServerEndpointNormalizer.TryNormalize(rawEndpoint, out NormalizedServerEndpoint normalized))
        {
            bool looksInsecureRemote = !string.IsNullOrWhiteSpace(rawEndpoint)
                && rawEndpoint.Trim().StartsWith("ws://", StringComparison.OrdinalIgnoreCase);

            return new ServerProbeOutcome
            {
                Status = looksInsecureRemote ? ServerProbeStatus.TlsRequired : ServerProbeStatus.InvalidEndpoint,
            };
        }

        bool hasPinnedKey = SocketSession.IsValidPublicKeyHex(pinnedPublicKeyHex);
        SocketSessionOptions options = new()
        {
            WebSocketUri = normalized.WebSocketUri,
            ServerPublicKeyHex = hasPinnedKey ? pinnedPublicKeyHex : null,
            AllowTofuProbe = !hasPinnedKey,
            Platform = platform,
            Build = build,
        };

        SocketSession session = new(options);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                WireHelloOutcome hello = await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
                if (hello.Status == WireHelloStatus.VersionMismatch)
                {
                    return new ServerProbeOutcome
                    {
                        Status = ServerProbeStatus.ProtocolVersionMismatch,
                        WebSocketUri = normalized.WebSocketUri,
                        HostKey = normalized.HostKey,
                        RequiredProtocolVersion = hello.RequiredVersion,
                    };
                }

                string observedKey = session.NegotiatedServerPublicKeyHex;
                if (!SocketSession.IsValidPublicKeyHex(observedKey))
                {
                    return new ServerProbeOutcome
                    {
                        Status = ServerProbeStatus.NetworkError,
                        WebSocketUri = normalized.WebSocketUri,
                        HostKey = normalized.HostKey,
                        Detail = "Server did not provide a valid X25519 identity key.",
                    };
                }

                return new ServerProbeOutcome
                {
                    Status = hasPinnedKey
                        ? ServerProbeStatus.TrustedPinned
                        : ServerProbeStatus.TofuConfirmationRequired,
                    WebSocketUri = normalized.WebSocketUri,
                    HostKey = normalized.HostKey,
                    ServerPublicKeyHex = observedKey,
                };
            }
            catch (NetworkException ex) when (hasPinnedKey && IsKeyMismatchFailure(ex))
            {
                return new ServerProbeOutcome
                {
                    Status = ServerProbeStatus.HostKeyMismatch,
                    WebSocketUri = normalized.WebSocketUri,
                    HostKey = normalized.HostKey,
                    Detail = ex.Message,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ServerProbeOutcome
                {
                    Status = ServerProbeStatus.NetworkError,
                    WebSocketUri = normalized.WebSocketUri,
                    HostKey = normalized.HostKey,
                    Detail = ex.Message,
                };
            }
        }
    }

    private static bool IsKeyMismatchFailure(NetworkException ex)
        => ex.Message.Contains("proof is invalid", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("Man-in-the-Middle", StringComparison.OrdinalIgnoreCase);
}
