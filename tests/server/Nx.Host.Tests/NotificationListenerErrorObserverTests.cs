// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Listener error observer wiring of the omnichannel host workers (no database).</summary>
public sealed class NotificationListenerErrorObserverTests
{
    [Fact]
    public void ListenerErrorObserver_LogsTypeNameOnly_NotMessageOrException()
    {
        RecordingLogger logger = new();

        OmnichannelHostLogging.ListenerErrorObserver(logger, "inbound")(new InvalidOperationException("secret customer text"));

        LogEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(3108, entry.EventId.Id);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("Listener=inbound", entry.Message, StringComparison.Ordinal);
        Assert.Contains("ExceptionType=InvalidOperationException", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret customer text", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public void ListenerErrorObserver_NullArguments_Throw()
    {
        _ = Assert.Throws<ArgumentNullException>(() => OmnichannelHostLogging.ListenerErrorObserver(null!, "inbound"));
        _ = Assert.Throws<ArgumentNullException>(() => OmnichannelHostLogging.ListenerErrorObserver(new RecordingLogger(), null!));
        Action<Exception> observer = OmnichannelHostLogging.ListenerErrorObserver(new RecordingLogger(), "inbound");
        _ = Assert.Throws<ArgumentNullException>(() => observer(null!));
    }

    [Fact]
    public async Task PostgresNotificationListener_ConnectFailure_InvokesTheErrorObserver()
    {
        TaskCompletionSource<Exception> observed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PostgresNotificationListener listener = new(
            "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=1",
            new FakeTimeProvider(),
            ex => observed.TrySetResult(ex));
        using CancellationTokenSource cts = new();

        Task run = listener.RunAsync(["nx_omni_inbound"], static (_, _, _) => Task.CompletedTask, static _ => Task.CompletedTask, cts.Token);
        Exception exception = await observed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);

        Assert.NotNull(exception);
        try
        {
            await run.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }
}
