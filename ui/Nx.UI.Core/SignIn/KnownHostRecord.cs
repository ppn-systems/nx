// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Persisted SSH-style known-host X25519 key pin for a Nalix WebSocket server.
/// </summary>
public sealed record KnownHostRecord(
    string HostKey,
    string WebSocketUrl,
    string PublicKeyHex,
    DateTimeOffset PinnedAtUtc);
