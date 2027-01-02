// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Handlers.Mapping;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

/// <summary>The wire mapper carries since when a channel account is down and whether no connector serves it.</summary>
public sealed class OmnichannelChannelHealthWireMapperTests
{
    private static readonly DateTimeOffset s_down = new(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_unserved = new(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ToWire_HealthyAccount_HasNoMomentAndIsServed()
    {
        ChannelAccountWire wire = ChannelAccountWireMapper.ToWire(Account(null, null));

        Assert.Equal(0, wire.DownSinceUnixMs);
        Assert.False(wire.IsUnserved);
    }

    [Fact]
    public void ToWire_DownAccount_CarriesTheStoredMoment()
    {
        ChannelAccountWire wire = ChannelAccountWireMapper.ToWire(Account(s_down, null));

        Assert.Equal(s_down.ToUnixTimeMilliseconds(), wire.DownSinceUnixMs);
        Assert.False(wire.IsUnserved);
    }

    [Fact]
    public void ToWire_UnservedAccount_CarriesTheUnservedMoment()
    {
        ChannelAccountWire wire = ChannelAccountWireMapper.ToWire(Account(null, s_unserved));

        Assert.Equal(s_unserved.ToUnixTimeMilliseconds(), wire.DownSinceUnixMs);
        Assert.True(wire.IsUnserved);
    }

    private static ChannelAccountRecord Account(DateTimeOffset? downSince, DateTimeOffset? unservedSince)
        => new()
        {
            OrganizationId = new OrganizationId(Guid.CreateVersion7()),
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            DownSince = downSince,
            UnservedSince = unservedSince,
            CreatedByMemberId = new MemberId(Guid.CreateVersion7()),
        };
}
