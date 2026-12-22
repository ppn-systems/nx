// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Tests;

/// <summary>Records every log entry so a failing integration test can print the server log.</summary>
internal sealed class CapturingLogger : ILogger
{
    private readonly ConcurrentQueue<string> _entries = new();
    private readonly ConcurrentQueue<string> _states = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        string message = DateTimeOffset.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
            + " [" + logLevel + "] " + formatter(state, exception);
        if (exception is not null)
        {
            message += Environment.NewLine + exception;
        }

        this._entries.Enqueue(message);

        // What a provider that renders the state, not the formatted text, would write.
        this._states.Enqueue(state?.ToString() ?? string.Empty);
    }

    public IReadOnlyCollection<string> Entries => this._entries;

    public IReadOnlyCollection<string> States => this._states;

    public string Dump() => string.Join(Environment.NewLine, this._entries);
}
