// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Runtime;

public sealed class ZaloRuntimeRegistryTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloUidLeases _leases = Substitute.For<IZaloUidLeases>();
    private readonly FakeTimeProvider _time = new();
    private readonly CapturingLogger _logger = new();
    private readonly ZaloRuntimeRegistry _registry;
    private TaskCompletionSource _released = NewSignal();

    public ZaloRuntimeRegistryTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        ZaloRuntimeServices services = new(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()),
            _time,
            _logger);

        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(true);
        _ = _leases.ReleaseAsync("uid-1", Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = call;
            _ = _released.TrySetResult();
            return Task.CompletedTask;
        });

        _registry = new ZaloRuntimeRegistry(services, _leases, 10);
    }

    public void Dispose()
    {
        _registry.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task RuntimeThatEndsItself_IsRemoved_AndItsLeaseReleasedOnce()
    {
        this.LoginFails();

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await _released.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        Assert.False(_registry.IsManaged(_account));
        Assert.Empty(_registry.ManagedAccounts);
        _ = _leases.Received(1).ReleaseAsync("uid-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAfterSelfTermination_AcquiresTheLeaseAgain_AndRuns()
    {
        this.LoginFails();
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await _released.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        _released = NewSignal();
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));

        _ = _leases.Received(2).TryAcquireAsync("uid-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StopAsync_AfterSelfTermination_DoesNotReleaseTwice()
    {
        this.LoginFails();
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await _released.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        await _registry.StopAsync(_account, default).ConfigureAwait(true);

        _ = _leases.Received(1).ReleaseAsync("uid-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LeaseReleaseThatFails_IsLoggedWithItsTypeOnly()
    {
        this.LoginFails();
        TaskCompletionSource tried = NewSignal();
        _ = _leases.ReleaseAsync("uid-1", Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = call;
            _ = tried.TrySetResult();
            return Task.FromException(new TimeoutException("SENTINEL"));
        });

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await tried.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        string line = Assert.Single(_logger.Lines, l => l.Contains("uid lease failed (TimeoutException)", StringComparison.Ordinal));
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OutOfMemoryException))]
    public async Task RuntimeThatEndsWithAnUnreportedFailure_IsLogged_AndItsLeaseReleased(Type failure)
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        bool thrown = false;
        _client.When(c => c.Dispose()).Do(_ =>
        {
            if (!thrown)
            {
                thrown = true;
                throw (Exception)Activator.CreateInstance(failure, "SENTINEL")!;
            }
        });

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await _released.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        string line = Assert.Single(_logger.Lines, l => l.Contains($"unreported failure ({failure.Name})", StringComparison.Ordinal));
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
        Assert.False(_registry.IsManaged(_account));
    }

    [Fact]
    public async Task ReplacedEntry_IsNotRemovedByTheOldRuntimesObserver()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()));

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));

        // Round-trips the registry gate, so the first runtime's observer has run before the assertions.
        await _registry.StopAsync(Guid.NewGuid(), default).ConfigureAwait(true);

        Assert.True(_registry.IsManaged(_account));
        _ = _leases.Received(1).ReleaseAsync("uid-1", Arg.Any<CancellationToken>());

        await _registry.StopAllAsync(s_wait).ConfigureAwait(true);
    }

    [Fact]
    public async Task ListenerThatIgnoresItsStop_KeepsTheLease_AndNoSecondOneStartsUntilItEnds()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        TaskCompletionSource listener = NewSignal();
        int listening = 0;
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = call;
                _ = Interlocked.Increment(ref listening);
                return listener.Task;
            });
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await UntilAsync(() => Volatile.Read(ref listening) == 1).ConfigureAwait(true);

        // A new start stops the old runtime, whose listener is given up after its limit.
        Task<bool> second = _registry.StartAsync(_organization, _account, false, default);
        await UntilAsync(() =>
        {
            _time.Advance(TimeSpan.FromSeconds(11));
            return second.IsCompleted;
        }).ConfigureAwait(true);

        Assert.False(await second.ConfigureAwait(true));
        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));
        Assert.True(_registry.IsAwaitingListenerEnd(_account));
        Assert.Equal(1, Volatile.Read(ref listening));
        _ = _leases.DidNotReceive().ReleaseAsync("uid-1", Arg.Any<CancellationToken>());
        _ = _accounts.Received().SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Degraded, "reconnecting", Arg.Any<CancellationToken>());
        string line = Assert.Single(_logger.Lines, l => l.Contains("did not end after its stop", StringComparison.Ordinal));
        Assert.Contains(_account.ToString(), line, StringComparison.Ordinal);

        listener.SetResult();
        await _released.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await UntilAsync(() => !_registry.IsAwaitingListenerEnd(_account)).ConfigureAwait(true);

        listener = NewSignal();
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await UntilAsync(() => Volatile.Read(ref listening) == 2).ConfigureAwait(true);
        listener.SetResult();
        await _registry.StopAllAsync(s_wait).ConfigureAwait(true);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(s_wait);
        while (!condition())
        {
            await Task.Delay(10, limit.Token).ConfigureAwait(false);
        }
    }

    // Fails without the ReleaseGateIfAlive fix: the observer's gate Release() threw ObjectDisposedException into a
    // detached task. The observer is parked inside the lease release (holding the gate) while the registry is
    // disposed, then resumed inline (continuations run synchronously on this thread), so the whole remainder of the
    // observer has finished before the GC check - no clock, no delay.
    [Fact]
    public async Task Dispose_WhileObservedRuntimeEnds_DoesNotThrowOrLeaveAFaultedTask()
    {
        this.LoginFails();
        TaskCompletionSource entered = NewSignal();
        TaskCompletionSource block = new();
        _ = _leases.ReleaseAsync("uid-1", Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = call;
            _ = entered.TrySetResult();
            return block.Task;
        });
        ConcurrentQueue<Exception> unobserved = new();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            _ = sender;
            unobserved.Enqueue(e.Exception);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
            await entered.Task.WaitAsync(s_wait).ConfigureAwait(true);

            _registry.Dispose();
            block.SetResult();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        Assert.Empty(unobserved);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void LoginFails()
        => _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("expired", 3));
}
