// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

public sealed class TypingTrackerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly Guid _self = Guid.CreateVersion7();
    private readonly Guid _room = Guid.CreateVersion7();
    private readonly Guid _other = Guid.CreateVersion7();

    [Fact]
    public void Entry_ExpiresSixSecondsAfterLastTrue()
    {
        TypingTracker tracker = new(_self, _time);
        tracker.Observe(_room, _other, true);

        _time.Advance(TimeSpan.FromSeconds(5.9));
        Assert.Equal([_other], tracker.GetTypers(_room));

        tracker.Observe(_room, _other, true);
        _time.Advance(TimeSpan.FromSeconds(5.9));
        Assert.Equal([_other], tracker.GetTypers(_room));

        _time.Advance(TimeSpan.FromSeconds(0.2));
        Assert.Empty(tracker.GetTypers(_room));
        Assert.False(tracker.HasEntries);
    }

    [Fact]
    public void Stop_RemovesEntryImmediately()
    {
        TypingTracker tracker = new(_self, _time);
        tracker.Observe(_room, _other, true);

        tracker.Observe(_room, _other, false);

        Assert.Empty(tracker.GetTypers(_room));
    }

    [Fact]
    public void OwnMemberId_IsIgnored()
    {
        TypingTracker tracker = new(_self, _time);

        tracker.Observe(_room, _self, true);

        Assert.Empty(tracker.GetTypers(_room));
        Assert.False(tracker.HasEntries);
    }
}
