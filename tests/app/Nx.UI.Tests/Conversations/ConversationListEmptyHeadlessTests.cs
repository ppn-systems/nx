// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Conversations;

/// <summary>The conversation list on screen says one thing when it has no conversation, and its action works by keyboard.</summary>
[Collection("Headless")]
public sealed class ConversationListEmptyHeadlessTests
{
    private const string Browse = "chat.channel.join_public";

    private static readonly string[] s_everyPart =
    [
        "EmptyListLoading",
        "EmptyListLoadFailed",
        "EmptyListRetryButton",
        "EmptyListNothingMatches",
        "EmptyListClearFilterButton",
        "EmptyListAllHidden",
        "EmptyListShowHiddenButton",
        "EmptyListNoChats",
        "EmptyListStartChatButton",
        "EmptyListBrowseGroupsButton",
        "EmptyListNoCustomerMessages",
        "EmptyListNoChannelAccount",
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheFirstLoad_ShowsOnlyTheLoadingLine(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            server.Time.Advance(LoadingPlaceholder.ShowDelay);

            AssertShows(view, "EmptyListLoading");
            Assert.Equal("Đang tải…", Part<TextBlock>(view, "EmptyListLoading").Text);

            answer.SetResult([EmptyListSession.Chat()]);
            await loading.ConfigureAwait(true);
            server.Time.Advance(LoadingPlaceholder.MinimumShown);
            AssertShows(view);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFailedLoad_ShowsTryAgain_WhichAsksAgain(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            server.Connect(WorkspaceConnectionState.Reconnecting);
            await vm.InitializeAsync().ConfigureAwait(true);
            AssertShows(view, "EmptyListLoadFailed", "EmptyListRetryButton");
            Assert.Equal("Không tải được danh sách hội thoại.", Part<TextBlock>(view, "EmptyListLoadFailed").Text);

            _ = server.Connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
            Press(view, "EmptyListRetryButton", "Thử lại");

            AssertShows(view, "EmptyListNoChats", "EmptyListStartChatButton", "EmptyListBrowseGroupsButton");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFilterThatHidesEverything_ShowsClear_WhichBringsTheRowsBack(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            server.Served(EmptyListSession.Chat());
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.ConversationList.FilterTabs[1].SelectCommand.Execute(null);

            AssertShows(view, "EmptyListNothingMatches", "EmptyListClearFilterButton");

            Press(view, "EmptyListClearFilterButton", "Xóa bộ lọc");

            AssertShows(view);
            _ = Assert.Single(vm.ConversationList.Conversations);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OnlyHiddenConversations_OfferToShowThem(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            server.Served(EmptyListSession.Chat() with { IsHidden = true });
            await vm.InitializeAsync().ConfigureAwait(true);

            AssertShows(view, "EmptyListAllHidden", "EmptyListShowHiddenButton");
            Assert.Equal("Tất cả hội thoại đang bị ẩn.", Part<TextBlock>(view, "EmptyListAllHidden").Text);

            Press(view, "EmptyListShowHiddenButton", vm.L.ShowHiddenConversationsMenu);

            AssertShows(view);
            _ = Assert.Single(vm.ConversationList.Conversations);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoChats_OffersAColleague_WhichOpensTheDialog(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (_, vm, view) =>
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            AssertShows(view, "EmptyListNoChats", "EmptyListStartChatButton", "EmptyListBrowseGroupsButton");

            Press(view, "EmptyListStartChatButton", "Nhắn tin cho đồng nghiệp");

            Assert.True(vm.NewDirectChatDialog.IsOpen);
            Assert.False(vm.BrowseGroupsDialog.IsOpen);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoChats_OffersThePublicGroups_WhichOpensTheList(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (_, vm, view) =>
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            Press(view, "EmptyListBrowseGroupsButton", "Xem nhóm công khai");

            Assert.True(vm.BrowseGroupsDialog.IsOpen);
            Assert.False(vm.NewDirectChatDialog.IsOpen);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WithoutTheRight_PublicGroupsAreNotOffered(bool compact)
        => RunAsync(compact, new EmptyListSession(), async (_, vm, view) =>
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            AssertShows(view, "EmptyListNoChats", "EmptyListStartChatButton");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheInbox_ShowsWhereCustomersAppear_AndNoChatAction(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            server.Rights(OmnichannelPermissions.Read);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            AssertShows(view, "EmptyListNoCustomerMessages");
            Assert.Equal("Tin nhắn của khách hàng sẽ hiện ở đây.", Part<TextBlock>(view, "EmptyListNoCustomerMessages").Text);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheInbox_WithNoAccountConnected_SaysWhoConnectsOne(bool compact)
        => RunAsync(compact, new EmptyListSession(Browse), async (server, vm, view) =>
        {
            _ = server.Session.ChannelAccounts.HasNoChannelAccount.Returns(true);
            await vm.InitializeAsync().ConfigureAwait(true);
            server.Rights(OmnichannelPermissions.Read);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            AssertShows(view, "EmptyListNoCustomerMessages", "EmptyListNoChannelAccount");
            Assert.Equal(
                "Chưa kết nối tài khoản kênh nào. Quản trị viên kết nối trên trang quản trị.",
                Part<TextBlock>(view, "EmptyListNoChannelAccount").Text);

            // It belongs to the inbox alone.
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            AssertShows(view, "EmptyListNoChats", "EmptyListStartChatButton", "EmptyListBrowseGroupsButton");
        });

    private static async Task RunAsync(bool compact, EmptyListSession server, Func<EmptyListSession, WorkspaceViewModel, ConversationListView, Task> test)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = server.Create(new LocalizationService { Locale = AppLocale.Vietnamese }, server.Time);
                await using (vm.ConfigureAwait(true))
                {
                    vm.SetCompactLayout(compact);
                    ConversationListView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 340, Height = 844, Content = view });
                    window.Show();
                    try
                    {
                        await test(server, vm, view).ConfigureAwait(true);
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

    private static T Part<T>(ConversationListView view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void AssertShows(ConversationListView view, params string[] shown)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(shown, s_everyPart.Where(name => Part<Control>(view, name).IsEffectivelyVisible));
    }

    // By keyboard, as a member without a pointer would, and under the name a screen reader says.
    private static void Press(ConversationListView view, string name, string spoken)
    {
        Dispatcher.UIThread.RunJobs();
        Button button = Part<Button>(view, name);
        Assert.Equal(spoken, ControlAutomationPeer.CreatePeerForElement(button).GetName());
        Assert.True(button.Focus(NavigationMethod.Tab));
        ((Window)TopLevel.GetTopLevel(button)!).KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
