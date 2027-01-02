// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.CustomerCare;

/// <summary>The "Customer channels" card of the omnichannel details pane.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CustomerChannelsCardTests
{
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly DateTimeOffset s_activity = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MergedChannels_ListTheOpenOneFirst_AndTheOtherRowOpensItsChat()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Push(session, Linked(s_facebook, unread: 2));

            Assert.Equal([ChannelVmFixture.Room, s_facebook], vm.CustomerInfo.CustomerChannels.Rows.Select(static r => r.RoomId));
            Assert.True(vm.CustomerInfo.CustomerChannels.Rows[0].IsOpen);
            Assert.Equal("2", vm.CustomerInfo.CustomerChannels.Rows[1].UnreadBadgeText);
            Assert.False(vm.CustomerInfo.CustomerChannels.ShowLinkHint);

            await vm.CustomerInfo.CustomerChannels.OpenCommand.ExecuteAsync(vm.CustomerInfo.CustomerChannels.Rows[0]).ConfigureAwait(true);
            Assert.Equal(ChannelVmFixture.Room, vm.Room.ActiveRoomId);

            vm.SetCompactLayout(true);
            vm.ToggleDetailsPaneCommand.Execute(null);
            Assert.True(vm.Navigation.IsMobileDetailsOpen);
            await vm.CustomerInfo.CustomerChannels.OpenCommand.ExecuteAsync(vm.CustomerInfo.CustomerChannels.Rows[1]).ConfigureAwait(true);

            Assert.Equal(s_facebook, vm.Room.ActiveRoomId);
            Assert.True(vm.Navigation.IsMobileConversationOpen);
            Assert.False(vm.Navigation.IsMobileDetailsOpen);
            Assert.Equal(s_facebook, vm.CustomerInfo.CustomerChannels.Rows[0].RoomId);
            Assert.True(vm.CustomerInfo.CustomerChannels.Rows[0].IsOpen);
        }
    }

    [Fact]
    public async Task Refresh_KeepsRowObjects_FollowsTheLanguage_AndDropsARoomThatLeavesTheContact()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Push(session, Linked(s_facebook));
            CustomerChannelRowViewModel[] rows = [.. vm.CustomerInfo.CustomerChannels.Rows];
            string viewing = rows[0].ViewingText;

            loc.ToggleLocale();

            Assert.Equal(rows, vm.CustomerInfo.CustomerChannels.Rows);
            Assert.NotEqual(viewing, rows[0].ViewingText);

            Push(session, Linked(s_facebook) with { ChannelContactId = Guid.CreateVersion7() });

            _ = Assert.Single(vm.CustomerInfo.CustomerChannels.Rows);
        }
    }

    [Fact]
    public async Task ContactsReload_WithoutTheLinkedRoom_RemovesItsRow()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Push(session, Linked(s_facebook));
            Assert.Equal(2, vm.CustomerInfo.CustomerChannels.Rows.Count);

            // The fixture's LoadRoomsAsync returns only the open room: the linked one is no longer visible.
            _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            session.Contacts.ContactsChanged += Raise.Event<Action>();

            Assert.Equal(ChannelVmFixture.Room, Assert.Single(vm.CustomerInfo.CustomerChannels.Rows).RoomId);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SingleChannel_ShowsTheLinkHintOnlyWithMergePermission(bool canMerge)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            canMerge ? FakeWorkspaceData.AllPermissions : OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _ = Assert.Single(vm.CustomerInfo.CustomerChannels.Rows);
            Assert.Equal(canMerge, vm.CustomerInfo.CustomerChannels.ShowLinkHint);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GroupOrEmptyContact_NeverListsOtherRooms(bool isGroup, bool emptyContact)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Guid contact = emptyContact ? Guid.Empty : ChannelVmFixture.Contact;
            Push(session, Linked(s_facebook) with { ChannelContactId = contact });
            Push(session, Linked(ChannelVmFixture.Room) with { ChannelContactId = contact, IsGroup = isGroup });

            Assert.Equal(ChannelVmFixture.Room, Assert.Single(vm.CustomerInfo.CustomerChannels.Rows).RoomId);
            Assert.False(vm.CustomerInfo.CustomerChannels.ShowLinkHint);
        }
    }

    [Theory]
    [InlineData(1280, 820)]
    [InlineData(390, 844)]
    public async Task Card_RendersBothRows_InWideAndCompactLayouts(int width, int height)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
                ConversationRoomItem open = Linked(ChannelVmFixture.Room) with { ExternalChannel = ChannelKind.ZaloPersonal, CustomerHandle = "0901234567" };
                IReadOnlyList<ConversationRoomItem> rooms = [open, Linked(s_facebook, unread: 2)];
                _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
                _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));

                FakeTimeProvider time = new(s_activity.AddMinutes(15));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                        if (vm.Navigation.IsCompactLayout)
                        {
                            vm.ToggleDetailsPaneCommand.Execute(null);
                        }

                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                        CustomerChannelsCardView card = Assert.Single(view.GetVisualDescendants().OfType<CustomerChannelsCardView>());
                        card.BringIntoView();
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                        Button[] rows = [.. card.GetVisualDescendants().OfType<Button>().Where(static b => b.DataContext is CustomerChannelRowViewModel)];
                        Assert.Equal(2, rows.Length);
                        Assert.All(rows, static r => Assert.True(r.IsEffectivelyVisible && r.Bounds.Height >= 44));

                        using WriteableBitmap? frame = window.CaptureRenderedFrame();
                        Assert.NotNull(frame);
                        if (Environment.GetEnvironmentVariable("NX_UI_SHOTS") is { Length: > 0 } folder)
                        {
                            frame.Save(Path.Combine(folder, $"customer-channels-{width}.png"), new PngBitmapEncoderOptions());
                        }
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

    private static ConversationRoomItem Linked(Guid roomId, int unread = 0) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.FacebookPage,
        Title = "Lan",
        ChannelContactId = ChannelVmFixture.Contact,
        UnreadCount = unread,
        LastSeq = unread,
        LastActivityAtUtc = s_activity,
    };

    private static void Push(IWorkspaceSession session, ConversationRoomItem room)
        => session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);
}
