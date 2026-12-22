// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Trust;

/// <summary>
/// Normalized WebSocket server endpoint and canonical host-pin key.
/// </summary>
/// <param name="WebSocketUri">Normalized <c>wss://</c> or <c>ws://</c> endpoint URI ending in <c>/ws/</c> or custom path.</param>
/// <param name="HostKey">Canonical host identity key (<c>host:port</c> lowercase).</param>
public readonly record struct NormalizedServerEndpoint(Uri WebSocketUri, string HostKey);
