// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Socket.Sessions;

/// <summary>The pinned server a session belongs to.</summary>
public sealed record SessionServer(string ServerPublicKeyHex, string HostKey, string WebSocketUrl);
