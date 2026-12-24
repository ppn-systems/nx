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
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The line of a search that did not work, in the sidebar and in the room's pane.</summary>
[Collection("Headless")]
public sealed class HeadlessSearchFailedTests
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
            using IDisposable window = Show(view);
            SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
            vm.ConversationList.SearchQuery = "an";
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await search.Settled.ConfigureAwait(true);
            Pump();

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
            Pump();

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
            using IDisposable window = Show(view);
            TextBlock failed = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "InChatSearchFailed");
            Assert.False(failed.IsVisible);

            vm.MessageTimeline.InChatSearch.Query = "an";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Assert.True(failed.IsEffectivelyVisible);
            Assert.Equal(vm.L.MemberSearchFailed, failed.Text);
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == vm.L.SearchNoResults);

            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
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

    private static IDisposable Show(Control view)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 800, Content = view });
        window.Show();
        Pump();
        return new Closer(window);
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    // A session whose first search fails and whose later ones find nothing.
    private static async Task RunAsync(Func<WorkspaceViewModel, FakeTimeProvider, Func<int>, Task> body)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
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
                _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
                int calls = 0;
                _ = session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                    .ReturnsForAnyArgs(_ => Task.FromResult(new MessageSearchPage(++calls == 1 ? OpStatus.Unavailable : OpStatus.Ok, [])));

                WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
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

    private sealed class Closer(Window window) : IDisposable
    {
        public void Dispose() => window.Close();
    }
}
