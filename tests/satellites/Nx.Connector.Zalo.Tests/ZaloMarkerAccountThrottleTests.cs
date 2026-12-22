// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Time.Testing;
using Nx.Connector.Zalo.Runtime;
using Xunit;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloMarkerAccountThrottleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
    private readonly ZaloMarkerAccountThrottle _throttle = new();
    private readonly Guid _account = Guid.CreateVersion7();

    [Fact]
    public void RegisterBlock_Doubles_FromTwoMinutes_CappedAtThirty()
    {
        foreach (int minutes in new[] { 2, 4, 8, 16, 30, 30 })
        {
            Assert.Equal(TimeSpan.FromMinutes(minutes), _throttle.RegisterBlock(_account, _time.GetUtcNow()));
        }
    }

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

    [Fact]
    public void Clear_ResetsTheCounter()
    {
        _ = _throttle.RegisterBlock(_account, _time.GetUtcNow());
        _ = _throttle.RegisterBlock(_account, _time.GetUtcNow());
        _throttle.Clear(_account);
        Assert.False(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
        Assert.Equal(TimeSpan.FromMinutes(2), _throttle.RegisterBlock(_account, _time.GetUtcNow()));
    }

    [Fact]
    public void LooksLikeBlock_ApiCode429_HttpStatus429_HttpText_AreBlocks()
    {
        Assert.True(ZaloMarkerAccountThrottle.LooksLikeBlock(new ZaloApiException("x", 429)));
        Assert.True(ZaloMarkerAccountThrottle.LooksLikeBlock(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests)));
        Assert.True(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("HTTP 429 Too Many")));
    }

    [Fact]
    public void LooksLikeBlock_TooManyRequestsTextWithoutHttp429_IsNotABlock()
    {
        Assert.False(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("Too Many Requests")));
        Assert.False(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("too many requests")));
        Assert.False(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("rate limit exceeded")));
        Assert.True(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("HTTP 429 Too Many Requests")));
    }

    [Fact]
    public void LooksLikeBlock_BareNumberInMessage_IsNotABlock()
    {
        Assert.False(ZaloMarkerAccountThrottle.LooksLikeBlock(new InvalidOperationException("order 429 failed")));
        Assert.False(ZaloMarkerAccountThrottle.LooksLikeBlock(new ZaloApiException("x", 5)));
    }

    [Fact]
    public void Throttle_IsPerAccount()
    {
        Guid other = Guid.CreateVersion7();
        _ = _throttle.RegisterBlock(_account, _time.GetUtcNow());
        Assert.True(_throttle.IsBlocked(_account, _time.GetUtcNow(), out _));
        Assert.False(_throttle.IsBlocked(other, _time.GetUtcNow(), out _));
    }
}
