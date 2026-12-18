// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking;

namespace Nx.Handlers.Session;

internal sealed class ConnectionState
{
    public required IConnection Connection { get; init; }

    public AuthenticatedPrincipal? Principal { get; set; }
}
