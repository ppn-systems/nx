// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

public sealed class ConversationMarkerPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AcceptsConversation_DirectOnZalo_True()
        => Assert.True(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Direct, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal)));

    [Fact]
    public void AcceptsConversation_GroupOnZalo_True()
        => Assert.True(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Group, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal)));

    [Fact]
    public void AcceptsConversation_GroupWithoutGroupsCapability_False()
    {
        ChannelCapabilities markersWithoutGroups = new(ChannelKind.ZaloPersonal, null, null, [], AccountLinking.QrLogin, groups: false, friendRequests: false, threadMarkers: true, mentions: false, historyPaging: ChannelHistoryPaging.None, externalAccountIdFormat: ExternalAccountIdFormat.Any, unofficialInterface: false);

        Assert.True(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Direct, markersWithoutGroups));
        Assert.False(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Group, markersWithoutGroups));
    }

    [Fact]
    public void AcceptsConversation_FacebookRow_False()
    {
        ChannelCapabilities facebook = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

        Assert.False(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Direct, facebook));
        Assert.False(ConversationMarkerPolicy.AcceptsConversation(ChannelConversationKind.Group, facebook));
    }

    [Fact]
    public void AcceptsConversation_UndefinedKind_False()
        => Assert.False(ConversationMarkerPolicy.AcceptsConversation((ChannelConversationKind)9, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal)));

    [Fact]
    public void ValidateMute_PastEnd_Rejected()
    {
        Assert.False(ConversationMarkerPolicy.ValidateMute(s_now.AddSeconds(-1), s_now));
        Assert.False(ConversationMarkerPolicy.ValidateMute(s_now, s_now));
    }

    [Fact]
    public void ValidateMute_BeyondMaxDuration_Rejected()
    {
        Assert.True(ConversationMarkerPolicy.ValidateMute(s_now + ConversationMarkerPolicy.MaxMuteDuration, s_now));
        Assert.False(ConversationMarkerPolicy.ValidateMute(s_now + ConversationMarkerPolicy.MaxMuteDuration + TimeSpan.FromSeconds(1), s_now));
    }

    [Fact]
    public void ValidateMute_ForeverSentinel_Accepted()
        => Assert.True(ConversationMarkerPolicy.ValidateMute(ConversationMarkerPolicy.MuteForever, s_now));

    [Fact]
    public void NextAttemptAt_AtMaxAttempts_IsNull()
    {
        _ = Assert.NotNull(ConversationMarkerPolicy.NextAttemptAt(s_now, ConversationMarkerPolicy.MaxAttempts - 1));
        Assert.Null(ConversationMarkerPolicy.NextAttemptAt(s_now, ConversationMarkerPolicy.MaxAttempts));
        Assert.Null(ConversationMarkerPolicy.NextAttemptAt(s_now, ConversationMarkerPolicy.MaxAttempts + 3));
    }

    [Fact]
    public void RetryDelay_DoublesAndCapsAtSixtyMinutes()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), ConversationMarkerPolicy.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(60), ConversationMarkerPolicy.RetryDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(120), ConversationMarkerPolicy.RetryDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(1920), ConversationMarkerPolicy.RetryDelay(7));
        Assert.Equal(TimeSpan.FromMinutes(60), ConversationMarkerPolicy.RetryDelay(8));
        Assert.Equal(TimeSpan.FromMinutes(60), ConversationMarkerPolicy.RetryDelay(200));
    }

    [Fact]
    public void BlockBackoff_StartsAtTwoMinutesAndCapsAtThirty()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), ConversationMarkerPolicy.BlockBackoff(1));
        Assert.Equal(TimeSpan.FromMinutes(4), ConversationMarkerPolicy.BlockBackoff(2));
        Assert.Equal(TimeSpan.FromMinutes(8), ConversationMarkerPolicy.BlockBackoff(3));
        Assert.Equal(TimeSpan.FromMinutes(16), ConversationMarkerPolicy.BlockBackoff(4));
        Assert.Equal(TimeSpan.FromMinutes(30), ConversationMarkerPolicy.BlockBackoff(5));
        Assert.Equal(TimeSpan.FromMinutes(30), ConversationMarkerPolicy.BlockBackoff(500));
    }

    [Fact]
    public void MuteSeconds_ForeverIsMinusOne_OtherwiseCeilingAtLeastOne()
    {
        Assert.Equal(-1L, ConversationMarkerPolicy.MuteSeconds(ConversationMarkerPolicy.MuteForever, s_now));
        Assert.Equal(61L, ConversationMarkerPolicy.MuteSeconds(s_now.AddSeconds(60).AddMilliseconds(1), s_now));
        Assert.Equal(60L, ConversationMarkerPolicy.MuteSeconds(s_now.AddSeconds(60), s_now));
        Assert.Equal(1L, ConversationMarkerPolicy.MuteSeconds(s_now.AddMilliseconds(5), s_now));
        Assert.Equal(1L, ConversationMarkerPolicy.MuteSeconds(s_now.AddSeconds(-30), s_now));
    }

    [Fact]
    public void IsExpired_AfterTwentyFourHours()
    {
        Assert.False(ConversationMarkerPolicy.IsExpired(s_now.AddHours(-23), s_now));
        Assert.False(ConversationMarkerPolicy.IsExpired(s_now.AddHours(-24), s_now));
        Assert.True(ConversationMarkerPolicy.IsExpired(s_now.AddHours(-24).AddSeconds(-1), s_now));
    }

    [Fact]
    public void TryFromWire_UndefinedKind_False()
    {
        Assert.False(ConversationMarkerChange.TryFromWire(default, true, 0, out _));
        Assert.False(ConversationMarkerChange.TryFromWire((ConversationMarkerKind)9, true, 0, out _));
    }

    [Fact]
    public void TryFromWire_MuteEnabledWithZero_False()
    {
        Assert.False(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Mute, true, 0, out _));
        Assert.False(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Mute, true, -2, out _));
    }

    [Fact]
    public void TryFromWire_MuteEnabledMinusOne_Forever()
    {
        Assert.True(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Mute, true, -1, out ConversationMarkerChange change));

        Assert.Equal(ConversationMarkerKind.Mute, change.Kind);
        Assert.True(change.Enabled);
        Assert.Equal(ConversationMarkerPolicy.MuteForever, change.MuteUntil);
    }

    [Fact]
    public void TryFromWire_PinWithMuteValue_False()
    {
        Assert.False(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Pin, true, 5, out _));
        Assert.False(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.ManualUnread, false, -1, out _));
        Assert.True(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Pin, true, 0, out ConversationMarkerChange pin));
        Assert.Equal(ConversationMarkerKind.Pin, pin.Kind);
        Assert.True(pin.Enabled);
    }

    [Fact]
    public void TryFromWire_MuteDisabled_IsUnmute()
    {
        Assert.True(ConversationMarkerChange.TryFromWire(ConversationMarkerKind.Mute, false, 0, out ConversationMarkerChange change));

        Assert.Equal(ConversationMarkerKind.Mute, change.Kind);
        Assert.False(change.Enabled);
        Assert.Null(change.MuteUntil);
    }
}
