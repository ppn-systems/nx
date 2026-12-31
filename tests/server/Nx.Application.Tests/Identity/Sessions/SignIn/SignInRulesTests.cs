// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Sessions;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>The decisions the domain makes from an organization's sign-in rules.</summary>
public sealed class SignInRulesTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Default_IsWhatTheConstantsSaid()
    {
        SignInRules rules = SignInRules.Default;

        Assert.True(rules.IsValid);
        Assert.Equal(DeviceSessionRecord.IdleLifetime, rules.IdleLifetime);
        Assert.Equal(DeviceSessionRecord.AbsoluteLifetime, rules.AbsoluteLifetime);
        Assert.Equal(SignInRules.UnlimitedDevices, rules.MaxDevices);
        Assert.True(rules.AllowsPassword("12345678"));
        Assert.False(rules.AllowsPassword("1234567"));
    }

    [Fact]
    public void LengthNeededFor_NamesTheLengthOnlyWhenThePasswordIsTooShort()
    {
        SignInRules rules = SignInRules.Default with { MinPasswordLength = 12 };

        Assert.Equal(12, rules.LengthNeededFor("elevenchars"));
        Assert.Equal(0, rules.LengthNeededFor("twelve-chars"));
    }

    // A row written before the rule was shortened still has its old end times; the rules decide all the same.
    [Theory]
    [InlineData(2, 90)]
    [InlineData(2, 2)]
    public void ASessionStoredUnderLongerRules_HasEndedByAShorterOne(int idle, int max)
    {
        DeviceSessionRecord session = DeviceSessionRecord.CreateNew(
            OrganizationId.NewVersion7(), MemberId.NewVersion7(), Guid.NewGuid(), "device", [1], s_start, SignInRules.Default);
        DateTimeOffset later = s_start + TimeSpan.FromDays(3);

        Assert.False(session.IsExpiredAt(later, SignInRules.Default));
        Assert.True(session.IsExpiredAt(later, SignInRules.Default with { SessionIdleDays = idle, SessionMaxDays = max }));
    }

    [Fact]
    public void ARecentlyUsedSessionOlderThanTheLatestEnd_HasEnded()
    {
        DeviceSessionRecord session = DeviceSessionRecord.CreateNew(
            OrganizationId.NewVersion7(), MemberId.NewVersion7(), Guid.NewGuid(), "device", [1], s_start, SignInRules.Default) with
        {
            LastSeenAt = s_start + TimeSpan.FromDays(9),
        };
        DateTimeOffset later = s_start + TimeSpan.FromDays(10);

        Assert.False(session.IsExpiredAt(later, SignInRules.Default));
        Assert.True(session.IsExpiredAt(later, SignInRules.Default with { SessionIdleDays = 5, SessionMaxDays = 5 }));
    }
}
