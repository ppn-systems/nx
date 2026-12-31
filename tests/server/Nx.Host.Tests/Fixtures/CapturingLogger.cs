// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Tests.Fixtures;

/// <summary>
/// Records every log entry so a failing integration test can print the server log. Each entry says how many thread pool
/// threads there were and how many work items waited for one, so that a starved host shows in the log.
/// </summary>
internal sealed class CapturingLogger(LogLevel minimumLevel = LogLevel.Information) : ILogger
{
    private readonly ConcurrentQueue<string> _entries = new();
    private readonly ConcurrentQueue<string> _states = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= minimumLevel;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!this.IsEnabled(logLevel))
        {
            return;
        }

        string message = DateTimeOffset.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
            + string.Create(CultureInfo.InvariantCulture, $"(threads={ThreadPool.ThreadCount},waiting={ThreadPool.PendingWorkItemCount})") // No space: the time stays the first word.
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
