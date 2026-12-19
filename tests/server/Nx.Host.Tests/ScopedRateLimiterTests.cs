// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking;
using Nx.Handlers.Throttling;
using Xunit;

namespace Nx.Host.Tests;

public sealed class ScopedRateLimiterTests
{
    private const string OfficeAddress = "203.0.113.7";
    private const int Rps = 20;
    private const double Burst = 10;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));

    [Fact]
    public void OfficeBehindOneAddress_500ClientsReconnectingInTheSameInstant_NoPacketIsDenied()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        int denied = 0;
        int total = 0;
        for (ulong id = 1; id <= 500; id++)
        {
            denied += this.SendHandshakeAndInitialRequests(limiter, id, endpoint, ref total);
        }

        Assert.Equal(6000, total);
        Assert.Equal(0, denied);
    }

    [Fact]
    public void OfficeBehindOneAddress_Of200Clients_SpreadOverSixSeconds_NoPacketIsDenied()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        int denied = 0;
        int total = 0;
        for (ulong id = 1; id <= 200; id++)
        {
            denied += this.SendHandshakeAndInitialRequests(limiter, id, endpoint, ref total);
            this._time.Advance(TimeSpan.FromMilliseconds(30));
        }

        Assert.Equal(2400, total);
        Assert.Equal(0, denied);
    }

    [Fact]
    public void SingleAbusiveConnection_ExceedingItsBurst_IsDeniedAtConnectionScopeThenLockedOut()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        for (int i = 1; i <= 10; i++)
        {
            Assert.True(limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst).Allowed, $"call {i}");
        }

        RateLimitVerdict eleventh = limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst);
        Assert.False(eleventh.Allowed);
        Assert.Equal(RateLimitScope.Connection, eleventh.DeniedBy);
        Assert.True(eleventh.RetryAfterMs > 0);

        for (int i = 12; i <= 15; i++)
        {
            Assert.False(limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst).Allowed, $"call {i}");
        }

        this._time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst).Allowed);
        this._time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst).Allowed);
    }

    [Fact]
    public void AbusiveConnection_DoesNotStarveAnotherConnectionOnTheSameAddress()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        for (int i = 0; i < 10_000; i++)
        {
            _ = limiter.EvaluateAttributed(1, endpoint, 0x1004, Rps, Burst);
        }

        for (int i = 0; i < 10; i++)
        {
            Assert.True(limiter.EvaluateAttributed(2, endpoint, 0x1004, Rps, Burst).Allowed, $"call {i}");
        }
    }

    [Fact]
    public void ManyAbusiveConnectionsFromOneAddress_AreCappedByTheAddressTier()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        int allowed = 0;
        int denied = 0;
        for (ulong id = 1; id <= 1000; id++)
        {
            RateLimitVerdict verdict = limiter.EvaluateAttributed(id, endpoint, 0x1004, Rps, Burst);
            if (verdict.Allowed)
            {
                allowed++;
            }
            else
            {
                denied++;
                Assert.Equal(RateLimitScope.Address, verdict.DeniedBy);
            }
        }

        Assert.Equal(500, allowed);
        Assert.Equal(500, denied);

        // 1000 per second refill, capped at the 500 burst.
        this._time.Advance(TimeSpan.FromSeconds(1));
        for (ulong id = 2001; id < 2501; id++)
        {
            Assert.True(limiter.EvaluateAttributed(id, endpoint, 0x1004, Rps, Burst).Allowed, $"connection {id}");
        }

        RateLimitVerdict next = limiter.EvaluateAttributed(3000, endpoint, 0x1004, Rps, Burst);
        Assert.False(next.Allowed);
        Assert.Equal(RateLimitScope.Address, next.DeniedBy);
    }

    [Fact]
    public void AddressFactorOne_ReproducesTheOldPerAddressLimit()
    {
        ScopedRateLimiter limiter = this.Create(1);
        FakeEndpoint endpoint = new(OfficeAddress);
        for (ulong id = 1; id <= 10; id++)
        {
            Assert.True(limiter.EvaluateAttributed(id, endpoint, 0x1004, Rps, Burst).Allowed, $"connection {id}");
        }

        RateLimitVerdict eleventh = limiter.EvaluateAttributed(11, endpoint, 0x1004, Rps, Burst);
        Assert.False(eleventh.Allowed);
        Assert.Equal(RateLimitScope.Address, eleventh.DeniedBy);
    }

    [Fact]
    public void DifferentAddresses_AreIndependent()
    {
        ScopedRateLimiter limiter = this.Create(1);
        FakeEndpoint first = new(OfficeAddress);
        FakeEndpoint second = new("203.0.113.8");
        for (ulong id = 1; id <= 20; id++)
        {
            _ = limiter.EvaluateAttributed(id, first, 0x1004, Rps, Burst);
        }

        Assert.False(limiter.EvaluateAttributed(21, first, 0x1004, Rps, Burst).Allowed);
        Assert.True(limiter.EvaluateAttributed(100, second, 0x1004, Rps, Burst).Allowed);
    }

    [Fact]
    public void InvalidAttributeValues_FallBackToFrameworkBucket()
    {
        ScopedRateLimiter limiter = this.Create();
        FakeEndpoint endpoint = new(OfficeAddress);
        for (int i = 1; i <= 64; i++)
        {
            Assert.True(limiter.EvaluateAttributed(1, endpoint, 0x1004, 0, 0).Allowed, $"call {i}");
        }

        RateLimitVerdict verdict = limiter.EvaluateAttributed(1, endpoint, 0x1004, 0, 0);
        Assert.False(verdict.Allowed);
        Assert.Equal(RateLimitScope.Connection, verdict.DeniedBy);
    }

    [Fact]
    public void IdleEntries_AreEvictedAfterThreeMinutes()
    {
        RateLimitSettings settings = RateLimitSettings.Default with { SweepEveryEvaluations = 16 };
        ScopedRateLimiter limiter = new(settings, this._time);
        FakeEndpoint idle = new("198.51.100.1");
        for (ulong id = 1; id <= 8; id++)
        {
            _ = limiter.EvaluateUnattributed(id, idle);
        }

        Assert.Equal(8, limiter.TrackedConnectionCount);
        Assert.Equal(1, limiter.TrackedAddressCount);

        this._time.Advance(TimeSpan.FromMinutes(4));
        FakeEndpoint active = new("198.51.100.2");
        for (int i = 0; i < 16; i++)
        {
            _ = limiter.EvaluateUnattributed(100, active);
        }

        Assert.Equal(1, limiter.TrackedConnectionCount);
        Assert.Equal(1, limiter.TrackedAddressCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void AddressFactorOutOfRange_Throws(int factor)
        => Assert.Throws<ArgumentOutOfRangeException>(() => RateLimitSettings.Default with { AddressFactor = factor });

    private ScopedRateLimiter Create(int factor = 50)
        => new(RateLimitSettings.Default with { AddressFactor = factor }, this._time);

    private int SendHandshakeAndInitialRequests(ScopedRateLimiter limiter, ulong id, FakeEndpoint endpoint, ref int total)
    {
        int denied = 0;
        for (int i = 0; i < 2; i++)
        {
            total++;
            denied += limiter.EvaluateUnattributed(id, endpoint).Allowed ? 0 : 1;
        }

        total++;
        denied += limiter.EvaluateAttributed(id, endpoint, 0x1004, Rps, Burst).Allowed ? 0 : 1;
        for (ushort op = 0x1010; op < 0x1019; op++)
        {
            total++;
            denied += limiter.EvaluateAttributed(id, endpoint, op, Rps, Burst).Allowed ? 0 : 1;
        }

        return denied;
    }

    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated by tests.")]
    private sealed class FakeEndpoint(string address) : INetworkEndpoint
    {
        public string Address { get; } = address;

        public int Port => 0;

        public bool HasPort => false;

        public bool IsIPv6 => false;

        public bool TryFormatAddress(Span<char> destination, out int charsWritten)
        {
            charsWritten = 0;
            if (destination.Length < this.Address.Length)
            {
                return false;
            }

            this.Address.CopyTo(destination);
            charsWritten = this.Address.Length;
            return true;
        }
    }
}
