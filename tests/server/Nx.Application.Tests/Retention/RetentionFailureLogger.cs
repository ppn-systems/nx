// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Tests.Retention;

/// <summary>
/// The logger of a test that runs a retention pass and expects every step to work. The pass keeps a failing step to itself, so this
/// logger throws when one is logged and the test fails. It also throws for a failed organization, so that the exception gets out of
/// <c>PurgeAllAsync</c> too. A test that wants a failing step uses another logger.
/// </summary>
internal sealed class RetentionFailureLogger : ILogger
{
    private const int OrganizationFailed = 2206;
    private const int StepFailed = 2261;

    public static readonly RetentionFailureLogger Instance = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (eventId.Id is StepFailed or OrganizationFailed)
        {
            throw new InvalidOperationException(formatter(state, exception));
        }
    }
}
