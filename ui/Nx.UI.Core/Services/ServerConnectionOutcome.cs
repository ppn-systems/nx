// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common.Server;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Result of probing a WebSocket endpoint against <see cref="Abstractions.IKnownHostStore"/>.
/// </summary>
public sealed record ServerConnectionOutcome(
    bool Succeeded,
    ServerProbeStatus Status,
    PinnedServerEndpoint? PinnedServer,
    PinnedServerEndpoint? PendingTofuServer,
    ushort RequiredProtocolVersion = 0,
    string Detail = "");
