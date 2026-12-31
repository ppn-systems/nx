// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Time.Testing;
using Nx.Connector.Zalo.Runtime;
using Xunit;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests.Runtime;

public sealed class ZaloMarkerAccountThrottleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
    private readonly ZaloMarkerAccountThrottle _throttle = new();
    private readonly Guid _account = Guid.CreateVersion7();

    [Fact]
    public void IsBlocked_TrueUntilBackoffElapsesOnFakeTime()
    {
        Assert.False(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
        DateTimeOffset start = _time.GetUtcNow();
        _ = _throttle.RegisterBlock(_account, start);
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out DateTimeOffset until));
        Assert.Equal(start.AddMinutes(2), until);
        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
    }

    public static TheoryData<Exception, bool> Failures => new()
    {
        { new ZaloApiException("x", 429), true },
        { new HttpRequestException("x", null, HttpStatusCode.TooManyRequests), true },
        { new InvalidOperationException("HTTP 429 Too Many"), true },
        { new InvalidOperationException("HTTP 429 Too Many Requests"), true },
        { new ZaloApiException("HTTP 429 Too Many Requests", null), true },
        { new InvalidOperationException("Too Many Requests"), false },
        { new InvalidOperationException("too many requests"), false },
        { new InvalidOperationException("rate limit exceeded"), false },
        { new InvalidOperationException("order 429 failed"), false },
        { new ZaloApiException("job 14290 failed", null), false },
        { new ZaloApiException("x", 5), false },
    };

    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public void LooksLikeBlock_TakesCode429OrHttp429Text_NeverABareNumber(Exception failure, bool block)
        => Assert.Equal(block, ZaloMarkerAccountThrottle.LooksLikeBlock(failure));

    [Fact]
    public void Throttle_IsPerAccount()
    {
        Guid other = Guid.CreateVersion7();
        _ = _throttle.RegisterBlock(_account, _time.GetUtcNow());
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
        Assert.False(_throttle.IsBlocked(other, _time.GetUtcNow(), out _));
    }
}
