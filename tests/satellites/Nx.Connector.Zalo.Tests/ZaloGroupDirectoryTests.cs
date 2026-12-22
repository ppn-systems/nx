// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloGroupDirectoryTests : IDisposable
{
    private const string GroupName = "Nhóm bán hàng bí mật";
    private const string GroupId = "g-9911223344";

    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();
    private readonly ZaloSession _session = TestData.Session(TestData.Material());
    private readonly ZaloGroupDirectory _directory;

    public ZaloGroupDirectoryTests()
    {
        _directory = new ZaloGroupDirectory(_api, _time, _logger);
        _ = _api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>())
            .Returns([new ZaloGroupInfo(GroupId, GroupName, null, 42, "o"), new ZaloGroupInfo("g-2", "Nhóm hai", "https://s120-ava-talk.zadn.vn/g/2.jpg?ts=1", 7, "o")]);
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Dispose_ReleasesTheGates_SoALaterRefreshThrows()
    {
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(31));
        _directory.Dispose();

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => _directory.GetAsync(_account, GroupId, _session, default)).ConfigureAwait(true);
    }

    [Fact]
    public async Task FirstLookup_FetchesOnce_ThenServesFromCache()
    {
        ZaloGroupMeta? first = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        ZaloGroupMeta? second = await _directory.GetAsync(_account, "g-2", _session, default).ConfigureAwait(true);

        Assert.Equal(new ZaloGroupMeta(GroupName, 42, null), first);
        Assert.Equal(new ZaloGroupMeta("Nhóm hai", 7, "https://s120-ava-talk.zadn.vn/g/2.jpg?ts=1"), second);
        _ = _api.Received(1).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownGroup_ReturnsNull_WithoutAnotherFetch()
    {
        Assert.Null(await _directory.GetAsync(_account, "g-unknown", _session, default).ConfigureAwait(true));
        Assert.Null(await _directory.GetAsync(_account, "g-unknown", _session, default).ConfigureAwait(true));
        Assert.Null(await _directory.GetAsync(_account, "g-other", _session, default).ConfigureAwait(true));

        _ = _api.Received(1).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refreshes_AfterTheInterval()
    {
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(31));
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);

        _ = _api.Received(2).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FailedRefresh_KeepsStaleList_AndBacksOff()
    {
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        _ = _api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>()).ThrowsAsync(new ZaloApiException("boom", 5));
        _time.Advance(TimeSpan.FromMinutes(31));

        ZaloGroupMeta? stale = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(4));
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);

        Assert.Equal(new ZaloGroupMeta(GroupName, 42, null), stale);
        _ = _api.Received(2).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());

        _time.Advance(TimeSpan.FromMinutes(6));
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);

        _ = _api.Received(3).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConcurrentLookups_AreSingleFlight()
    {
        TaskCompletionSource<IReadOnlyList<ZaloGroupInfo>> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>()).Returns(release.Task);

        // Called directly, each lookup runs up to its first wait, so all eight are in flight before the list arrives.
        Task<ZaloGroupMeta?>[] lookups = [.. Enumerable.Range(0, 8).Select(_ => _directory.GetAsync(_account, GroupId, _session, default))];
        release.SetResult([new ZaloGroupInfo(GroupId, GroupName, null, 42, "o")]);
        ZaloGroupMeta?[] results = await Task.WhenAll(lookups).ConfigureAwait(true);

        Assert.All(results, r => Assert.Equal(new ZaloGroupMeta(GroupName, 42, null), r));
        _ = _api.Received(1).GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logs_CarryNoGroupNameOrId()
    {
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);
        _ = _api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<CancellationToken>()).ThrowsAsync(new ZaloApiException(GroupName + GroupId, 5));
        _time.Advance(TimeSpan.FromMinutes(31));
        _ = await _directory.GetAsync(_account, GroupId, _session, default).ConfigureAwait(true);

        Assert.True(_logger.Messages.Count >= 2);
        Assert.All(_logger.Messages, m =>
        {
            Assert.DoesNotContain(GroupName, m, StringComparison.Ordinal);
            Assert.DoesNotContain(GroupId, m, StringComparison.Ordinal);
        });
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_messages)
                {
                    return [.. _messages];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            lock (_messages)
            {
                _messages.Add(formatter(state, exception) + (exception?.ToString() ?? string.Empty).Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }
}
