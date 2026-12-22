// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Handlers.Internal;

/// <summary>
/// The logger handed to Nalix. Its diagnostics bridge logs the exception object of an internal fault, a handler's included,
/// so the exception is replaced by its <see cref="FaultDescription"/> before it reaches <paramref name="inner"/>.
/// </summary>
internal sealed class FaultRedactingLogger(ILogger inner) : ILogger
{
    private readonly ILogger _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => _inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        if (exception is null)
        {
            _inner.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        _inner.Log(
            logLevel,
            eventId,
            (State: state, Fault: exception, Formatter: formatter),
            exception: null,
            static (entry, _) => entry.Formatter(entry.State, null) + "\n" + FaultDescription.Describe(entry.Fault));
    }
}
