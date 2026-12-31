// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Common;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Protocol;

/// <summary>Wire-mapper validation of client-supplied timestamps (no host, no containers).</summary>
public sealed class WireInputValidationHandlerTests
{
    [Fact]
    public void TryToRoleGrants_EmptyOrNull_ReturnsTrueWithEmptySlugsAndNullExpiries()
    {
        Assert.True(IdentityWireMapper.TryToRoleGrants([], out string[] emptySlugs, out IReadOnlyList<DateTimeOffset?>? empty));
        Assert.Empty(emptySlugs);
        Assert.Null(empty);
        Assert.True(IdentityWireMapper.TryToRoleGrants(null, out string[] noneSlugs, out IReadOnlyList<DateTimeOffset?>? none));
        Assert.Empty(noneSlugs);
        Assert.Null(none);
    }

    [Fact]
    public void TryToRoleGrants_ZeroMeansNoExpiry()
    {
        Assert.True(IdentityWireMapper.TryToRoleGrants([RoleGrantWire.Permanent("member")], out string[] slugs, out IReadOnlyList<DateTimeOffset?>? parsed));
        Assert.Equal(["member"], slugs);
        Assert.NotNull(parsed);
        Assert.Null(Assert.Single(parsed));
    }

    [Fact]
    public void TryToRoleGrants_AtMax_ReturnsTrue()
    {
        Assert.True(IdentityWireMapper.TryToRoleGrants([new RoleGrantWire { Slug = "member", ExpiresAtUnixMs = WireTimestamp.MaxUnixMs }], out _, out IReadOnlyList<DateTimeOffset?>? parsed));
        _ = Assert.NotNull(Assert.Single(parsed!));
    }

    [Theory]
    [InlineData(WireTimestamp.MaxUnixMs + 1)]
    [InlineData(-1L)]
    public void TryToRoleGrants_OutOfRange_ReturnsFalseWithoutThrowing(long value)
    {
        RoleGrantWire[] grants = [RoleGrantWire.Permanent("member"), new RoleGrantWire { Slug = "auditor", ExpiresAtUnixMs = value }];
        Assert.False(IdentityWireMapper.TryToRoleGrants(grants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? parsed));
        Assert.Empty(slugs);
        Assert.Null(parsed);
    }

    [Fact]
    public void TryToRoleGrants_SlugsAndExpiriesAlwaysSameLength()
    {
        RoleGrantWire[] grants = [RoleGrantWire.Permanent("a"), new RoleGrantWire { Slug = "b", ExpiresAtUnixMs = 1_798_000_000_000L }, RoleGrantWire.Permanent("c")];
        Assert.True(IdentityWireMapper.TryToRoleGrants(grants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc));
        Assert.Equal(3, slugs.Length);
        Assert.Equal(3, expiresAtUtc!.Count);

        Assert.False(IdentityWireMapper.TryToRoleGrants([RoleGrantWire.Permanent("a"), null!], out _, out _));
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
