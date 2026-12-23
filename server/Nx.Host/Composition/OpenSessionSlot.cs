// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Realtime;

namespace Nx.Host.Composition;

/// <summary>
/// The open connections for services that are built before the host's connection registry exists. Empty until
/// <see cref="Inner"/> is set.
/// </summary>
internal sealed class OpenSessionSlot : IOpenSessionConnections
{
    public IOpenSessionConnections? Inner { get; set; }

    public IReadOnlyCollection<OpenSession> ListOpenSessions() => this.Inner?.ListOpenSessions() ?? [];

    public Task CloseSessionAsync(OpenSession session, CancellationToken ct = default)
        => this.Inner?.CloseSessionAsync(session, ct) ?? Task.CompletedTask;
}
