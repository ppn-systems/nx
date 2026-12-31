// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

public sealed class ConversationMarkerReconcilerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_readAt = s_now;
    private static readonly ChannelCapabilities s_zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);

    [Fact]
    public void Plan_ProviderPinnedLocalNot_EmitsPinTrue()
    {
        ConversationMarkerLocalState state = State("t1");
        ConversationMarkerPulledChange change = Assert.Single(Plan([state], pinned: ["t1"]));
        Assert.Equal(state.ConversationId, change.ConversationId);
        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
        Assert.True(change.Change.Enabled);
    }

    [Fact]
    public void Plan_LocalPinnedProviderAbsent_EmitsPinFalse()
    {
        ConversationMarkerPulledChange change = Assert.Single(Plan([State("t1") with { Pinned = true }], pinned: ["other"]));
        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
        Assert.False(change.Change.Enabled);
    }

    [Fact]
    public void Plan_PinPending_IsSkipped_PendingLocalIntentWins()
        => Assert.Empty(Plan([State("t1") with { PinPending = true }], pinned: ["t1"]));

    [Fact]
    public void Plan_LocalUpdatedAfterReadAt_IsSkipped_NewerLocalWriteWins()
        => Assert.Empty(Plan([State("t1") with { UpdatedAt = s_readAt.AddSeconds(1) }], pinned: ["t1"]));

    [Fact]
    public void Plan_MuteWithinTolerance_EmitsNothing()
        => Assert.Empty(Plan(
            [State("t1") with { MutedUntil = s_now.AddHours(1) }],
            muted: new Dictionary<string, DateTimeOffset> { ["t1"] = s_now.AddHours(1).AddSeconds(30) }));

    [Fact]
    public void Plan_MuteEndDiffers_EmitsMute()
    {
        DateTimeOffset end = s_now.AddHours(3);
        ConversationMarkerPulledChange change = Assert.Single(Plan(
            [State("t1") with { MutedUntil = s_now.AddHours(1) }],
            muted: new Dictionary<string, DateTimeOffset> { ["t1"] = end }));
        Assert.Equal(ConversationMarkerKind.Mute, change.Change.Kind);
        Assert.True(change.Change.Enabled);
        Assert.Equal(end, change.Change.MuteUntil);
    }

    [Fact]
    public void Plan_ProviderForeverMute_EmitsMuteForever()
    {
        ConversationMarkerPulledChange change = Assert.Single(Plan(
            [State("t1")],
            muted: new Dictionary<string, DateTimeOffset> { ["t1"] = ConversationMarkerPolicy.MuteForever }));
        Assert.Equal(ConversationMarkerPolicy.MuteForever, change.Change.MuteUntil);
        Assert.Empty(Plan(
            [State("t1") with { MutedUntil = ConversationMarkerPolicy.MuteForever }],
            muted: new Dictionary<string, DateTimeOffset> { ["t1"] = ConversationMarkerPolicy.MuteForever }));
    }

    [Fact]
    public void Plan_ProviderMuteAbsentLocalActive_EmitsUnmute()
    {
        ConversationMarkerPulledChange change = Assert.Single(Plan(
            [State("t1") with { MutedUntil = s_now.AddHours(1) }],
            muted: new Dictionary<string, DateTimeOffset> { ["other"] = s_now.AddHours(2) }));
        Assert.Equal(ConversationMarkerKind.Mute, change.Change.Kind);
        Assert.False(change.Change.Enabled);
    }

    [Fact]
    public void Plan_PastLocalMuteNoProviderMute_EmitsNothing()
        => Assert.Empty(Plan(
            [State("t1") with { MutedUntil = s_now.AddHours(-1) }],
            muted: new Dictionary<string, DateTimeOffset> { ["other"] = s_now.AddHours(2) }));

    [Fact]
    public void Plan_UnreadSetAndClear()
    {
        ConversationMarkerLocalState a = State("a");
        ConversationMarkerLocalState b = State("b") with { ManualUnread = true };
        IReadOnlyList<ConversationMarkerPulledChange> changes = Plan([a, b], unread: ["a", "keep"]);
        Assert.Equal(2, changes.Count);
        Assert.True(changes.Single(c => c.ConversationId == a.ConversationId).Change.Enabled);
        Assert.False(changes.Single(c => c.ConversationId == b.ConversationId).Change.Enabled);
    }

    [Fact]
    public void Plan_EmptyProviderLists_NeverClear()
        => Assert.Empty(Plan(
            [State("t1") with { Pinned = true, MutedUntil = s_now.AddHours(1), ManualUnread = true }],
            pinned: [],
            muted: new Dictionary<string, DateTimeOffset>(),
            unread: []));

    [Fact]
    public void Plan_ConfirmedEmptyLists_ClearEachKind()
    {
        IReadOnlyList<ConversationMarkerPulledChange> changes = Plan(
            [State("t1") with { Pinned = true, MutedUntil = s_now.AddHours(1), ManualUnread = true }],
            pinned: [],
            muted: new Dictionary<string, DateTimeOffset>(),
            unread: [],
            pinnedConfirmed: true,
            mutedConfirmed: true,
            unreadConfirmed: true);

        Assert.Equal(3, changes.Count);
        ConversationMarkerPulledChange pin = Assert.Single(changes, static c => c.Change.Kind == ConversationMarkerKind.Pin);
        Assert.False(pin.Change.Enabled);
        ConversationMarkerPulledChange mute = Assert.Single(changes, static c => c.Change.Kind == ConversationMarkerKind.Mute);
        Assert.False(mute.Change.Enabled);
        ConversationMarkerPulledChange unread = Assert.Single(changes, static c => c.Change.Kind == ConversationMarkerKind.ManualUnread);
        Assert.False(unread.Change.Enabled);
    }

    [Fact]
    public void Plan_ConfirmedFlagIsPerKind()
    {
        ConversationMarkerPulledChange change = Assert.Single(Plan(
            [State("t1") with { Pinned = true, MutedUntil = s_now.AddHours(1), ManualUnread = true }],
            pinned: [],
            muted: new Dictionary<string, DateTimeOffset>(),
            unread: [],
            pinnedConfirmed: true));

        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
        Assert.False(change.Change.Enabled);
    }

    [Fact]
    public void Plan_ConfirmedFlagWithNullList_EmitsNothing()
        => Assert.Empty(Plan(
            [State("t1") with { Pinned = true, MutedUntil = s_now.AddHours(1), ManualUnread = true }],
            pinnedConfirmed: true,
            mutedConfirmed: true,
            unreadConfirmed: true));

    [Fact]
    public void Plan_NullProviderList_ProducesNoChangeOfThatKind()
    {
        ConversationMarkerLocalState state = State("t1") with { Pinned = true, MutedUntil = s_now.AddHours(1), ManualUnread = true };
        Assert.Empty(Plan([state]));
        ConversationMarkerPulledChange change = Assert.Single(Plan([state], pinned: ["x"]));
        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
    }

    [Fact]
    public void Plan_GroupWithoutGroupsCapability_IsSkipped()
    {
        ChannelCapabilities noGroups = new(ChannelKind.ZaloPersonal, null, null, [], AccountLinking.QrLogin, groups: false, friendRequests: false, threadMarkers: true, mentions: false, historyPaging: ChannelHistoryPaging.None, externalAccountIdFormat: ExternalAccountIdFormat.Any, unofficialInterface: false);
        ConversationMarkerLocalState group = State("g1") with { ConversationKind = ChannelConversationKind.Group };
        Assert.Empty(ConversationMarkerReconciler.Plan(Snapshot([group]), Provider(["g1"], null, null), noGroups, s_now));
        _ = Assert.Single(ConversationMarkerReconciler.Plan(Snapshot([group]), Provider(["g1"], null, null), s_zalo, s_now));
    }

    [Fact]
    public void Plan_KindsAreIndependent_PendingMuteDoesNotBlockPin()
    {
        ConversationMarkerPulledChange change = Assert.Single(Plan(
            [State("t1") with { MutePending = true }],
            pinned: ["t1"],
            muted: new Dictionary<string, DateTimeOffset> { ["t1"] = s_now.AddHours(1) }));
        Assert.Equal(ConversationMarkerKind.Pin, change.Change.Kind);
    }

    [Fact]
    public void Plan_OutputIsOrderedByConversationThenKind()
    {
        ConversationMarkerLocalState low = State("a") with { ConversationId = new Guid("00000000-0000-0000-0000-000000000001") };
        ConversationMarkerLocalState high = State("b") with { ConversationId = new Guid("00000000-0000-0000-0000-000000000002") };
        IReadOnlyList<ConversationMarkerPulledChange> changes = Plan(
            [high, low],
            pinned: ["a", "b"],
            muted: new Dictionary<string, DateTimeOffset> { ["a"] = s_now.AddHours(1), ["b"] = s_now.AddHours(1) },
            unread: ["a", "b"]);
        Assert.Equal(
            [
                (low.ConversationId, ConversationMarkerKind.Pin),
                (low.ConversationId, ConversationMarkerKind.Mute),
                (low.ConversationId, ConversationMarkerKind.ManualUnread),
                (high.ConversationId, ConversationMarkerKind.Pin),
                (high.ConversationId, ConversationMarkerKind.Mute),
                (high.ConversationId, ConversationMarkerKind.ManualUnread),
            ],
            [.. changes.Select(c => (c.ConversationId, c.Change.Kind))]);
    }

    [Fact]
    public void LocalState_ToString_DoesNotContainThreadId()
        => Assert.DoesNotContain("thread-secret-777", State("thread-secret-777").ToString(), StringComparison.Ordinal);

    private static ConversationMarkerLocalState State(string thread)
        => new()
        {
            ConversationId = Guid.CreateVersion7(),
            ProviderThreadId = thread,
            ConversationKind = ChannelConversationKind.Direct,
        };

    private static ConversationMarkerLocalSnapshot Snapshot(IReadOnlyList<ConversationMarkerLocalState> states) => new(s_readAt, states);

    private static ConversationMarkerProviderSnapshot Provider(
        string[]? pinned,
        IReadOnlyDictionary<string, DateTimeOffset>? muted,
        string[]? unread,
        bool pinnedConfirmed = false,
        bool mutedConfirmed = false,
        bool unreadConfirmed = false)
        => new(
            pinned is null ? null : new HashSet<string>(pinned),
            muted,
            unread is null ? null : new HashSet<string>(unread),
            pinnedConfirmed,
            mutedConfirmed,
            unreadConfirmed);

    private static IReadOnlyList<ConversationMarkerPulledChange> Plan(
        IReadOnlyList<ConversationMarkerLocalState> states,
        string[]? pinned = null,
        IReadOnlyDictionary<string, DateTimeOffset>? muted = null,
        string[]? unread = null,
        bool pinnedConfirmed = false,
        bool mutedConfirmed = false,
        bool unreadConfirmed = false)
        => ConversationMarkerReconciler.Plan(Snapshot(states), Provider(pinned, muted, unread, pinnedConfirmed, mutedConfirmed, unreadConfirmed), s_zalo, s_now);
}
