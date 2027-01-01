// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nalix.Abstractions.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Friends;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Friends;

public sealed class ChannelFriendRequestPolicyTests
{
    [Theory]
    [InlineData("0912345678", "0912345678")]
    [InlineData("+84 912 345 678", "84912345678")]
    [InlineData("(091) 234-5678", "0912345678")]
    public void TryNormalizePhone_AcceptsAndReturnsDigitsOnly(string input, string expected)
    {
        Assert.True(ChannelFriendRequestPolicy.TryNormalizePhone(input, out string digits));
        Assert.Equal(expected, digits);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12345678")]
    [InlineData("1234567890123456")]
    [InlineData("09a1234567")]
    [InlineData("++84912345678")]
    [InlineData("84912345678;1")]
    public void TryNormalizePhone_RejectsInvalidInput(string? input)
    {
        Assert.False(ChannelFriendRequestPolicy.TryNormalizePhone(input, out string digits));
        Assert.Empty(digits);
    }

    [Fact]
    public void TryNormalizeGreeting_FollowsTheRules()
    {
        Assert.True(ChannelFriendRequestPolicy.TryNormalizeGreeting(null, out string? none));
        Assert.Null(none);
        Assert.True(ChannelFriendRequestPolicy.TryNormalizeGreeting("   ", out string? blank));
        Assert.Null(blank);
        Assert.True(ChannelFriendRequestPolicy.TryNormalizeGreeting(new string('a', 120), out string? max));
        Assert.Equal(120, max!.Length);
        Assert.False(ChannelFriendRequestPolicy.TryNormalizeGreeting(new string('a', 121), out _));
        Assert.False(ChannelFriendRequestPolicy.TryNormalizeGreeting("hi\nthere", out _));
        Assert.True(ChannelFriendRequestPolicy.TryNormalizeGreeting("  hi  ", out string? trimmed));
        Assert.Equal("hi", trimmed);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 10)]
    [InlineData(3, 30)]
    [InlineData(4, 360)]
    [InlineData(10, 360)]
    [InlineData(-1, 0)]
    public void PauseFor_FollowsTheBackoffTable(int blocks, int minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), ChannelFriendRequestPolicy.PauseFor(blocks));

    [Fact]
    public void Settings_DefaultIsEnabledWithThirtyPerDay()
    {
        Assert.True(ChannelFriendRequestSettings.Default.Enabled);
        Assert.Equal(30, ChannelFriendRequestSettings.Default.DailyCap);
        Assert.Equal(ChannelFriendRequestSettings.Default, ChannelFriendRequestSettings.Parse(null, null));
        Assert.Equal(ChannelFriendRequestSettings.Default, ChannelFriendRequestSettings.Parse(string.Empty, "  "));
    }

    [Fact]
    public void Settings_ParseAcceptsValidValues()
    {
        ChannelFriendRequestSettings on = ChannelFriendRequestSettings.Parse("true", "15");
        Assert.True(on.Enabled);
        Assert.Equal(15, on.DailyCap);
        Assert.True(ChannelFriendRequestSettings.Parse("1", null).Enabled);
        Assert.False(ChannelFriendRequestSettings.Parse("FALSE", null).Enabled);
        Assert.False(ChannelFriendRequestSettings.Parse("0", null).Enabled);
    }

    [Theory]
    [InlineData("maybe", null, ChannelFriendRequestSettings.EnabledVariable)]
    [InlineData(null, "0", ChannelFriendRequestSettings.DailyCapVariable)]
    [InlineData(null, "101", ChannelFriendRequestSettings.DailyCapVariable)]
    [InlineData(null, "abc", ChannelFriendRequestSettings.DailyCapVariable)]
    public void Settings_ParseRejectsInvalidValues_NamingTheVariableButNotTheValue(string? enabled, string? cap, string variable)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ChannelFriendRequestSettings.Parse(enabled, cap));

        Assert.Contains(variable, error.Message, StringComparison.Ordinal);
        string raw = enabled ?? cap!;
        if (raw is "maybe" or "abc" or "101")
        {
            Assert.DoesNotContain(raw, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Settings_ConstructorRejectsOutOfRangeCap()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelFriendRequestSettings(true, 0));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelFriendRequestSettings(true, 101));
    }

    [Fact]
    public void FriendRequestSend_IsSensitive_AndNotImpliedByWildcards()
    {
        Assert.True(Permissions.IsSensitiveExplicitOnly(Permissions.OmnichannelFriendRequestSend));
        Assert.Contains(Permissions.OmnichannelFriendRequestSend, (IEnumerable<string>)Permissions.AllNodes);

        EffectivePermissionSet wildcard = Holding("*", "omnichannel.*");
        Assert.False(wildcard.HasPermission(Permissions.OmnichannelFriendRequestSend));

        EffectivePermissionSet explicitGrant = Holding(Permissions.OmnichannelFriendRequestSend);
        Assert.True(explicitGrant.HasPermission(Permissions.OmnichannelFriendRequestSend));
    }

    private static EffectivePermissionSet Holding(params string[] permissions)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = OrganizationId.NewVersion7(),
                Id = RoleId.NewVersion7(),
                Slug = "test",
                DisplayName = "Test",
                Priority = 10,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = false,
                Permissions = [.. permissions],
                Inherits = [],
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
        ]);
}
