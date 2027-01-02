// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Rooms.Search;

/// <summary>The line of a search that did not work, in the sidebar and in the room's pane.</summary>
[Collection("Headless")]
public sealed class SearchFailedHeadlessTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f5a1");

    [Theory]
    [InlineData("vi-VN", "Không tìm được. Vui lòng thử lại.", "Thử lại")]
    [InlineData("en-US", "The search failed. Please try again.", "Retry")]
    public async Task Sidebar_ShowsTheLine_AndTheButtonSearchesAgain(string culture, string line, string retry)
    {
        await RunAsync(async (vm, time, calls) =>
        {
            vm.L.Locale = culture == "en-US" ? AppLocale.English : AppLocale.Vietnamese;
            ConversationListView view = new() { DataContext = vm };
            using IDisposable window = HeadlessViews.Show(view, 900, 800);
            SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
            vm.ConversationList.SearchQuery = "an";
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await search.Settled.ConfigureAwait(true);
            HeadlessViews.Pump();

            // The results part is built when the search first shows.
            StackPanel failed = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "SidebarSearchFailed");
            Assert.True(failed.IsEffectivelyVisible);
            Assert.Equal(line, Assert.Single(failed.GetVisualChildren().OfType<TextBlock>()).Text);
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == vm.L.SidebarSearchNoMessages);

            Button button = Assert.Single(failed.GetVisualChildren().OfType<Button>());
            Assert.Equal(retry, button.Content);
            _ = button.Focus();
            ((Window)TopLevel.GetTopLevel(button)!).KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

            // Asked at once: a button that waited as typing does would leave a clock nobody moves.
            Assert.Equal(2, calls());
            await search.Settled.ConfigureAwait(true);
            HeadlessViews.Pump();

            Assert.False(failed.IsVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomPane_ShowsTheLine_OnlyAfterAFailure()
    {
        await RunAsync(async (vm, _, _) =>
        {
            vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
            ConversationDetailsView view = new() { DataContext = vm };
            using IDisposable window = HeadlessViews.Show(view, 900, 800);
            TextBlock failed = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "InChatSearchFailed");
            Assert.False(failed.IsVisible);

            vm.MessageTimeline.InChatSearch.Query = "an";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessViews.Pump();

            Assert.True(failed.IsEffectivelyVisible);
            Assert.Equal(vm.L.MemberSearchFailed, failed.Text);
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == vm.L.SearchNoResults);

            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessViews.Pump();
            Assert.False(failed.IsVisible);
        }).ConfigureAwait(true);
    }

    // Through the workspace, as a phone does it: nothing is asked from the Me tab, and leaving it asks.
    [Fact]
    public async Task MeTab_SendsNoSearch_AndLeavingItDoes()
    {
        await RunAsync(async (vm, time, calls) =>
        {
            vm.SetCompactLayout(true);
            SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
            vm.ConversationList.SearchQuery = "an";

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.PersonalMe).ConfigureAwait(true);
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await search.Settled.ConfigureAwait(true);
            Assert.Equal(0, calls());

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await search.Settled.ConfigureAwait(true);
            Assert.Equal(1, calls());
        }).ConfigureAwait(true);
    }

    // A session whose first search fails and whose later ones find nothing.
    private static async Task RunAsync(Func<WorkspaceViewModel, FakeTimeProvider, Func<int>, Task> body)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                IWorkspaceSession session = TestSessions.Substitute();
                _ = session.Account.Returns(new ServerAccountDescriptor
                {
                    ScopeKey = "0123456789abcdef",
                    Server = null!,
                    OrganizationId = Guid.CreateVersion7(),
                    OrganizationName = "Organization",
                    MemberId = Guid.CreateVersion7(),
                    DisplayName = "Lê Minh",
                });
                ConversationRoomItem room = new()
                {
                    RoomId = s_room,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
                _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
                _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
                _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
                int calls = 0;
                _ = session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                    .ReturnsForAnyArgs(_ => Task.FromResult(new MessageSearchPage(++calls == 1 ? OpStatus.Unavailable : OpStatus.Ok, [])));

                WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                    await body(vm, time, () => calls).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
