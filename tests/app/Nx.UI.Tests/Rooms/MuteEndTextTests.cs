// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Workspace;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The sentence that says until when a conversation is muted, in the details panel and on the list row.</summary>
public sealed class MuteEndTextTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;

    // 09:00 UTC is 16:00 in the zone of these tests.
    private static readonly DateTimeOffset s_now = NotifyLevelWorkspaceHarness.Now;
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone("test+7", TimeSpan.FromHours(7), "test+7", "test+7");

    private static ConversationRoomItem Room(DateTimeOffset? until, bool muted = true)
        => NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default) with { IsMuted = muted, MutedUntilUtc = until };

    private static ConversationRoomItem Customer(DateTimeOffset? until, bool muted = true)
        => Room(until, muted) with { Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.Direct, ExternalChannel = ChannelKind.ZaloPersonal };

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(ConversationRoomItem room)
    {
        NotifyLevelWorkspaceHarness h = new([room], new SingleThreadUIDispatcher());
        h.Time.SetLocalTimeZone(s_zone);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        if (room.Section == WorkspaceSection.Omnichannel)
        {
            await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        }

        await h.Vm.SelectRoomAsync(s_active).ConfigureAwait(true);
        return h;
    }

    private static string RowText(NotifyLevelWorkspaceHarness h) => h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_active).MuteText;

    private static void AssertBoth(NotifyLevelWorkspaceHarness h, string expected)
    {
        Assert.Equal(expected, h.Vm.Room.ActiveRoomMuteText);
        Assert.Equal(expected, RowText(h));
    }

    private static Task WaitForTextAsync(NotifyLevelWorkspaceHarness h, string expected)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Vm.Room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(h.Vm.Room.ActiveRoomMuteText) && h.Vm.Room.ActiveRoomMuteText == expected)
            {
                _ = reached.TrySetResult();
            }
        };
        return reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [SingleThreadTheory]
    [InlineData(60, "Tắt thông báo đến 17:00", "Notifications are muted until 17:00")]
    [InlineData(600, "Tắt thông báo đến 02:00 ngày 20/12/2026", "Notifications are muted until 02:00 on 20/12/2026")]
    public async Task TimedMute_SaysTheEndInTheUsersZone_InBothLanguages(int minutes, string vietnamese, string english)
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(s_now.AddMinutes(minutes))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, vietnamese);
            int raised = 0;
            h.Vm.Room.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(h.Vm.Room.ActiveRoomMuteText) ? 1 : 0;

            h.Vm.L.Locale = AppLocale.English;

            Assert.True(raised >= 1);
            AssertBoth(h, english);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MuteWithoutAnEnd_SaysSoInWords(bool sentinel)
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(sentinel ? DateTimeOffset.MaxValue : null)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, "Tắt thông báo cho đến khi được bật lại");
            h.Vm.L.Locale = AppLocale.English;
            AssertBoth(h, "Notifications are muted until turned back on");
        }
    }

    [SingleThreadFact]
    public async Task ExpiredMute_SaysNothing()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(s_now.AddMinutes(-1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, string.Empty);
        }
    }

    [SingleThreadFact]
    public async Task MuteEnds_TheTextGoesAway()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(s_now.AddHours(1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task gone = WaitForTextAsync(h, string.Empty);

            h.Time.Advance(TimeSpan.FromHours(1));
            await gone.ConfigureAwait(true);

            AssertBoth(h, string.Empty);
        }
    }

    [SingleThreadFact]
    public async Task MidnightInTheUsersZone_DropsTheDay_AndTheEndStillClearsTheText()
    {
        // Ends at 08:00 of the next local day; local midnight is 8 hours from now.
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(s_now.AddHours(16))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, "Tắt thông báo đến 08:00 ngày 20/12/2026");
            Task today = WaitForTextAsync(h, "Tắt thông báo đến 08:00");

            h.Time.Advance(TimeSpan.FromHours(8));
            await today.ConfigureAwait(true);
            AssertBoth(h, "Tắt thông báo đến 08:00");

            Task gone = WaitForTextAsync(h, string.Empty);
            h.Time.Advance(TimeSpan.FromHours(8));
            await gone.ConfigureAwait(true);
            AssertBoth(h, string.Empty);
        }
    }

    [SingleThreadFact]
    public async Task OpeningAnotherConversation_RaisesItsText()
    {
        ConversationRoomItem other = Room(s_now.AddHours(1)) with { RoomId = NotifyLevelWorkspaceHarness.OtherRoom };
        NotifyLevelWorkspaceHarness h = new([Room(null, muted: false), other], new SingleThreadUIDispatcher());
        h.Time.SetLocalTimeZone(s_zone);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(s_active).ConfigureAwait(true);
            string shown = h.Vm.Room.ActiveRoomMuteText;
            h.Vm.Room.PropertyChanged += (_, e) => shown = e.PropertyName == nameof(h.Vm.Room.ActiveRoomMuteText) ? h.Vm.Room.ActiveRoomMuteText : shown;

            await h.Vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);

            Assert.Equal("Tắt thông báo đến 17:00", shown);
        }
    }

    [SingleThreadFact]
    public async Task ChangeFromAnotherDevice_ChangesTheText()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Room(null, muted: false)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, string.Empty);
            int raised = 0;
            h.Vm.Room.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(h.Vm.Room.ActiveRoomMuteText) ? 1 : 0;

            IReadOnlyList<ConversationRoomItem> fresh = [Room(s_now.AddHours(1))];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(fresh);

            Assert.True(raised >= 1);
            AssertBoth(h, "Tắt thông báo đến 17:00");
        }
    }

    [SingleThreadFact]
    public async Task CustomerConversation_ChangedByAColleague_ChangesTheText()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(Customer(null, muted: false)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            AssertBoth(h, string.Empty);
            int raised = 0;
            h.Vm.Room.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(h.Vm.Room.ActiveRoomMuteText) ? 1 : 0;

            h.Session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Customer(s_now.AddHours(4)));

            Assert.True(raised >= 1);
            AssertBoth(h, "Tắt thông báo đến 20:00");
        }
    }
}
