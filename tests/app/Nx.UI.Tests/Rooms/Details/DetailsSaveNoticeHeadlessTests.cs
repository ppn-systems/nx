// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

/// <summary>A failed save in the details drawer shows one notice, beside the control that was used.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DetailsSaveNoticeHeadlessTests
{
    private static readonly Guid s_otherRoom = Guid.Parse("01930000-0000-7000-8000-00000000e2ff");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPin_ShowsOneNoticeByTheQuickActions(bool customer)
        => await RunAsync(customer, muted: false, async (vm, view) =>
        {
            await vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            AssertOneNotice<IdentityCardView>(vm, view);
        }).ConfigureAwait(true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedUnmute_ShowsOneNoticeByTheQuickActions(bool customer)
        => await RunAsync(customer, muted: true, async (vm, view) =>
        {
            await vm.Room.MuteDialog.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            AssertOneNotice<IdentityCardView>(vm, view);
        }).ConfigureAwait(true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedMute_LeavesTheNoticeToTheDialog_UntilItCloses(bool customer)
        => await RunAsync(customer, muted: false, async (vm, view) =>
        {
            await vm.Room.MuteDialog.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.Room.MuteDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.Empty(Notices(vm, view));

            vm.Room.MuteDialog.CloseCommand.Execute(null);
            Pump();

            AssertOneNotice<IdentityCardView>(vm, view);
        }).ConfigureAwait(true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedMuteAndPin_ShareOneNotice(bool customer)
        => await RunAsync(customer, muted: true, async (vm, view) =>
        {
            await vm.Room.MuteDialog.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            AssertOneNotice<IdentityCardView>(vm, view);
        }).ConfigureAwait(true);

    [Fact]
    public async Task OpeningAnotherRoom_RemovesTheNotices()
        => await RunAsync(customer: false, muted: false, async (vm, view) =>
        {
            await vm.Room.RoomActions.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.Room.RoomActions.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.Equal(2, Notices(vm, view).Count);

            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
            Pump();

            Assert.Equal(s_otherRoom, vm.Room.ActiveRoomId);
            Assert.Empty(Notices(vm, view));
        }).ConfigureAwait(true);

    // A customer room has no hide switch: its drawer does not show the privacy card.
    [Fact]
    public async Task FailedHide_ShowsOneNoticeByTheSwitch()
        => await RunAsync(customer: false, muted: false, async (vm, view) =>
        {
            await vm.Room.RoomActions.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            AssertOneNotice<PrivacySectionView>(vm, view);
        }).ConfigureAwait(true);

    [Fact]
    public async Task SectionHeader_TellsItsTitleAndWhetherItIsOpen()
        => await RunAsync(customer: false, muted: false, (vm, view) =>
        {
            SectionHeaderButton header = view.GetVisualDescendants().OfType<SectionHeaderButton>()
                .Single(b => b.Name == "TogglePrivacySectionButton");
            Assert.Equal(vm.L.SectionPrivacySettingsTitle, AutomationProperties.GetName(header));
            Assert.Equal(vm.L.SectionExpandedState, AutomationProperties.GetItemStatus(header));

            vm.Room.DetailsDrawer.TogglePrivacyCommand.Execute(null);
            Pump();

            Assert.Equal(vm.L.SectionCollapsedState, AutomationProperties.GetItemStatus(header));
            return Task.CompletedTask;
        }).ConfigureAwait(true);

    private static List<TextBlock> Notices(WorkspaceViewModel vm, ConversationDetailsView view)
        => [.. view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text == vm.L.SaveFailedNotice)];

    private static void AssertOneNotice<TCard>(WorkspaceViewModel vm, ConversationDetailsView view)
        where TCard : Control
        => _ = Assert.Single(Notices(vm, view)).GetVisualAncestors().OfType<TCard>().First();

    private static void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(bool customer, bool muted, Func<WorkspaceViewModel, ConversationDetailsView, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                ConversationRoomItem room = new()
                {
                    RoomId = ChannelVmFixture.Room,
                    Section = customer ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat,
                    Kind = customer ? ConversationKind.ExternalCustomer : ConversationKind.PublicChannel,
                    ExternalChannel = customer ? ChannelKind.ZaloPersonal : null,
                    ChannelContactId = customer ? ChannelVmFixture.Contact : Guid.Empty,
                    Title = "Lan",
                    IsMuted = muted,
                    MutedUntilUtc = muted ? DateTimeOffset.MaxValue : null,
                };
                IReadOnlyList<ConversationRoomItem> rooms = [room, room with { RoomId = s_otherRoom, IsMuted = false, MutedUntilUtc = null }];
                IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
                _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
                _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
                _ = session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(OpStatus.Forbidden));

                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    await vm.SwitchSectionCommand.ExecuteAsync(room.Section).ConfigureAwait(true);
                    await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                    Assert.Equal(customer, vm.Room.IsOmnichannelRoom);
                    ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                    Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 1200, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        Assert.Empty(Notices(vm, view));
                        await body(vm, view).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
