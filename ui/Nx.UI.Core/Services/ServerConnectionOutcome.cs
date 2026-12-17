// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Result of probing a Nalix WebSocket endpoint against <see cref="Trust.IKnownHostStore"/>.
/// </summary>
public sealed record ServerConnectionOutcome(
    bool Succeeded,
    ServerConnectionFailure Failure,
    PinnedServerEndpoint? PinnedServer,
    PinnedServerEndpoint? PendingTofuServer,
    ushort RequiredProtocolVersion = 0,
    string Detail = "");
