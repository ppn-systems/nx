// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
        => SocketCallGuard.StatusAsync(() => _socket.EditMessageAsync(roomId, messageId, body, ct));

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => SocketCallGuard.StatusAsync(() => _socket.RecallMessageAsync(roomId, messageId, ct));
}
