// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.Core.Trust;

/// <summary>
/// Persisted SSH-style known-host X25519 key pin for a Nalix WebSocket server.
/// </summary>
public sealed record KnownHostRecord(
    string HostKey,
    string WebSocketUrl,
    string PublicKeyHex,
    string SshFingerprint,
    DateTimeOffset PinnedAtUtc);
