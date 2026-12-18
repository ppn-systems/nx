// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.C2S;
using Nx.Domain.Common;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Wire-mapper validation of client-supplied timestamps (no host, no containers).</summary>
public sealed class WireInputValidationHandlerTests
{
    [Fact]
    public void TryParseRoleExpiries_EmptyOrNull_ReturnsTrueWithNullParsed()
    {
        Assert.True(IdentityWireMapper.TryParseRoleExpiries([], out IReadOnlyList<DateTimeOffset?>? empty));
        Assert.Null(empty);
        Assert.True(IdentityWireMapper.TryParseRoleExpiries(null, out IReadOnlyList<DateTimeOffset?>? none));
        Assert.Null(none);
    }

    [Fact]
    public void TryParseRoleExpiries_ZeroMeansNoExpiry()
    {
        Assert.True(IdentityWireMapper.TryParseRoleExpiries([0L], out IReadOnlyList<DateTimeOffset?>? parsed));
        Assert.NotNull(parsed);
        Assert.Null(Assert.Single(parsed));
    }

    [Fact]
    public void TryParseRoleExpiries_AtMax_ReturnsTrue()
    {
        Assert.True(IdentityWireMapper.TryParseRoleExpiries([WireTimestamp.MaxUnixMs], out IReadOnlyList<DateTimeOffset?>? parsed));
        _ = Assert.NotNull(Assert.Single(parsed!));
    }

    [Theory]
    [InlineData(WireTimestamp.MaxUnixMs + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void TryParseRoleExpiries_OutOfRange_ReturnsFalseWithoutThrowing(long value)
    {
        Assert.False(IdentityWireMapper.TryParseRoleExpiries([1L, value], out IReadOnlyList<DateTimeOffset?>? parsed));
        Assert.Null(parsed);
    }

    [Theory]
    [InlineData(WireTimestamp.MaxUnixMs + 1, 0L)]
    [InlineData(0L, long.MaxValue)]
    public void TryToAuditLogQuery_WithBoundsAboveMax_ReturnsFalse(long from, long to)
    {
        using ListAuditLog packet = new() { FromUnixMs = from, ToUnixMs = to };

        Assert.False(IdentityWireMapper.TryToAuditLogQuery(packet, out _));
    }
}
