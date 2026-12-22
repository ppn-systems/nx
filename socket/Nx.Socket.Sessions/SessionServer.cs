// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>The pinned server a session belongs to.</summary>
public sealed record SessionServer(string ServerPublicKeyHex, string HostKey, string WebSocketUrl);
