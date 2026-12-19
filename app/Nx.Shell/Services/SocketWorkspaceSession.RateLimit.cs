// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Socket.Abstractions;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession : IRateLimitWorkspaceSession
{
    /// <inheritdoc />
    public event Action? RateLimited
    {
        add
        {
            if (_socket is IRateLimitSignal signal)
            {
                signal.RateLimitRejected += value;
            }
        }

        remove
        {
            if (_socket is IRateLimitSignal signal)
            {
                signal.RateLimitRejected -= value;
            }
        }
    }
}
