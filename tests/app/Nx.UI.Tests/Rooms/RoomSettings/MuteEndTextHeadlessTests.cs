// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Details.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

/// <summary>The end of a timed mute on screen: both quick-action views and the mute icon of the list row.</summary>
[Collection("Headless")]
public sealed class MuteEndTextHeadlessTests
{
    [Theory]
    [InlineData(false, AppLocale.Vietnamese, "Tắt thông báo đến 02:00 ngày 21/12/2026")]
    [InlineData(false, AppLocale.English, "Notifications are muted until 02:00 on 21/12/2026")]
    [InlineData(true, AppLocale.Vietnamese, "Tắt thông báo đến 02:00 ngày 21/12/2026")]
    [InlineData(true, AppLocale.English, "Notifications are muted until 02:00 on 21/12/2026")]
    public async Task TimedMute_ShowsTheEndInsideThePanel_AndOnTheListRow(bool customer, AppLocale locale, string expected)
        => await RunAsync(customer, locale, (vm, panel, list) =>
        {
            UserControl actions = customer
                ? panel.GetVisualDescendants().OfType<OmnichannelQuickActionsView>().Single()
                : panel.GetVisualDescendants().OfType<RoomQuickActionsView>().Single();
            TextBlock text = actions.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "MuteStateText");

            Assert.True(text.IsEffectivelyVisible);
            Assert.Equal(expected, text.Text);
            Point origin = text.TranslatePoint(default, panel) ?? throw new InvalidOperationException("The text is not in the panel.");
            Assert.True(origin.X >= 0 && origin.X + text.Bounds.Width <= panel.Bounds.Width, $"The text leaves the panel: {origin.X} + {text.Bounds.Width}.");
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 0.5, "The text is wider than its box.");
            Assert.True(text.Bounds.Height > 0);

            PathIcon icon = list.GetVisualDescendants().OfType<PathIcon>().Single(i => i.IsEffectivelyVisible && Equals(ToolTip.GetTip(i), expected));
            Assert.Equal(expected, AutomationProperties.GetName(icon));
        }).ConfigureAwait(true);

    private static Task RunAsync(bool customer, AppLocale locale, Action<WorkspaceViewModel, ConversationDetailsView, ConversationListView> body)
    {
        // Four hours from 22:00 ends on the next day, which gives the long form of the sentence.
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 22, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        return HeadlessViews.InWorkspaceAsync(
            time,
            async (vm, fake) =>
            {
                IReadOnlyList<ConversationRoomItem> rooms = await fake.LoadRoomsAsync().ConfigureAwait(true);
                ConversationRoomItem room = rooms.First(r => !r.IsMuted
                    && !r.IsHidden
                    && (customer
                        ? r.Section == WorkspaceSection.Omnichannel && r.ExternalChannel == Nx.Contracts.Omnichannel.ChannelKind.ZaloPersonal
                        : r.Section == WorkspaceSection.InternalChat && r.Kind != ConversationKind.Direct));
                await vm.SwitchSectionCommand.ExecuteAsync(room.Section).ConfigureAwait(true);
                await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                await vm.Room.MuteDialog.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
                vm.Room.MuteDialog.SelectOptionCommand.Execute(1);
                await vm.Room.MuteDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

                ConversationDetailsView panel = new() { DataContext = vm, Width = DetailsPaneWidths.LegacyMinimum };
                ConversationListView list = new() { DataContext = vm, Width = 360 };
                using (HeadlessViews.Show(panel, DetailsPaneWidths.LegacyMinimum, 900))
                using (HeadlessViews.Show(list, 360, 900))
                {
                    body(vm, panel, list);
                }
            },
            localization: new LocalizationService { Locale = locale });
    }
}
