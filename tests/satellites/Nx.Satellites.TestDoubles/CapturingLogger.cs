// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Nx.Satellites.TestDoubles;

/// <summary>Captures formatted log lines, each with the whole text of its exception, so tests can assert nothing sensitive reaches the logs.</summary>
public sealed class CapturingLogger : ILogger
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];
    private int _errors;

    /// <summary>A snapshot of the captured lines.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    /// <summary>How many lines were logged at <see cref="LogLevel.Error"/> or above.</summary>
    public int ErrorCount => Volatile.Read(ref _errors);

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        string line = formatter(state, exception) + (exception is null ? string.Empty : " " + exception);
        if (logLevel >= LogLevel.Error)
        {
            _ = Interlocked.Increment(ref _errors);
        }

        lock (_gate)
        {
            _lines.Add(line);
        }
    }
}
