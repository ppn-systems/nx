// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>Turns SIGTERM and Ctrl+C into one cancellation, and keeps the process alive so that it can stop by itself.</summary>
public sealed class StopSignals : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly PosixSignalRegistration _terminate;
    private readonly ConsoleCancelEventHandler _interrupt;

    /// <summary>Starts listening.</summary>
    public StopSignals()
    {
        _terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            _stop.Cancel();
        });
        _interrupt = (_, e) =>
        {
            e.Cancel = true;
            _stop.Cancel();
        };
        Console.CancelKeyPress += _interrupt;
    }

    /// <summary>Cancelled by the first stop signal.</summary>
    public CancellationToken Token => _stop.Token;

    /// <inheritdoc />
    public void Dispose()
    {
        Console.CancelKeyPress -= _interrupt;
        _terminate.Dispose();
        _stop.Dispose();
    }
}
