// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Runtime;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

/// <summary>A failure is logged with its error type only: the exception can hold a phone number, a user id or message text.</summary>
public sealed class MessengerLogExceptionTests
{
    private const string Phone = "0900000000";
    private const string UserId = "psid-7788990011";
    private const string Text = "xin chào, đơn hàng của tôi đâu";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task SweepFailure_LogsTheErrorTypesOnly()
    {
        IChannelRegistryStore registry = Substitute.For<IChannelRegistryStore>();
        _ = registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException($"{Phone} {UserId} {Text}", new FormatException($"{Text} {UserId} {Phone}")));
        IChannelAccountStore accounts = Substitute.For<IChannelAccountStore>();
        FakeTimeProvider time = new();
        RecordingLogger logger = new();
        MessengerOutboundDelivery sender = new(Substitute.For<IOutboundJobStore>(), accounts, Substitute.For<IMessengerGraphClient>(), TestData.Options(), time, NullLogger.Instance, TestData.MediaGate);
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()));
        MessengerConnectorSupervisor supervisor = new(
            registry,
            accounts,
            listener,
            sender,
            Substitute.For<IMessengerMediaSignal>(),
            TimeSpan.FromSeconds(30),
            time,
            logger);
        using CancellationTokenSource cts = new();
        Task run = supervisor.RunAsync(cts.Token);

        time.Advance(TimeSpan.FromSeconds(30));
        (string message, Exception? exception) = await logger.First.WaitAsync(s_wait).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Null(exception);
        Assert.Contains("Sweep failed (InvalidOperationException > FormatException)", message, StringComparison.Ordinal);
        Assert.DoesNotContain(Phone, message, StringComparison.Ordinal);
        Assert.DoesNotContain(UserId, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Text, message, StringComparison.Ordinal);
    }

    // Keeps the exception argument apart from the text, so passing the exception object cannot go unnoticed.
    private sealed class RecordingLogger : ILogger
    {
        private readonly TaskCompletionSource<(string Message, Exception? Exception)> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(string Message, Exception? Exception)> First => _first.Task;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _ = _first.TrySetResult((formatter(state, exception), exception));
    }
}
