// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking;
using Nx.Contracts.Common;

namespace Nx.Handlers.Session;

internal sealed class NxConnectionState
{
    public required ulong ConnectionId { get; init; }

    public required IConnection Connection { get; init; }

    public required ushort ProtocolVersion { get; init; }

    public required ClientPlatform Platform { get; init; }

    public required string Build { get; init; }

    public NxAuthenticatedPrincipal? Principal { get; set; }
}
