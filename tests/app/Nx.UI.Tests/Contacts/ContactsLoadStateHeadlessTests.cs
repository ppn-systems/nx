// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Controls.Lists;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>What the tabs of the contacts show while they load, when the read failed and once they are known.</summary>
[Collection("Headless")]
public sealed class ContactsLoadStateHeadlessTests
{
    private const int Phone = 360;
    private const int Desktop = 1320;

    private static readonly ContactsSubTab[] s_tabs =
        [ContactsSubTab.FriendsList, ContactsSubTab.FriendRequests, ContactsSubTab.GroupInvitations];

    [Theory]
    [InlineData(Phone)]
    [InlineData(Desktop)]
    public Task AQuickAnswer_NeverShowsTheBlocks(int width)
        => RunAsync(width, async page =>
        {
            bool shown = false;
            page.Vm.Contacts.Placeholder.PropertyChanged += (_, _) => shown = true;
            page.Advance(199);
            page.Answer(Friends(2));
            await page.Opened.ConfigureAwait(true);
            page.Advance(1000);

            Assert.False(shown);
            Assert.Equal(["rows"], page.Shows(ContactsSubTab.FriendsList));
        });

    [Theory]
    [InlineData(Phone)]
    [InlineData(Desktop)]
    public Task ASlowAnswer_ShowsTheBlocks_AndItsRowsAtOnce(int width)
        => RunAsync(width, async page =>
        {
            page.Advance(199);
            Assert.All(s_tabs, tab => Assert.Empty(page.Shows(tab)));
            page.Advance(1);
            Assert.All(s_tabs, tab => Assert.Equal(["loading"], page.Shows(tab)));
            page.NothingSaysNone();
            page.Save("loading");

            // Friends and no requests: the friends wait for nothing, the empty tabs keep their time.
            page.Advance(50);
            page.Answer(Friends(2));
            await page.Opened.ConfigureAwait(true);
            page.Pump();
            Assert.Equal(["rows"], page.Shows(ContactsSubTab.FriendsList));
            Assert.Equal(["loading", "loading"], page.Shows(ContactsSubTab.FriendRequests));
            Assert.Equal(["loading"], page.Shows(ContactsSubTab.GroupInvitations));

            page.Advance(300);
            Assert.Equal(["none", "none"], page.Shows(ContactsSubTab.FriendRequests));
            Assert.Equal(["none"], page.Shows(ContactsSubTab.GroupInvitations));
        });

    [Theory]
    [InlineData(Phone)]
    [InlineData(Desktop)]
    public Task ASlowEmptyAnswer_SaysNoneOnlyAfterTheBlocks(int width)
        => RunAsync(width, async page =>
        {
            page.Advance(250);
            page.Answer(new ContactsSnapshot());
            await page.Opened.ConfigureAwait(true);
            page.Advance(200);
            Assert.Equal(["loading"], page.Shows(ContactsSubTab.FriendsList));

            page.Advance(110);
            Assert.Equal(["none"], page.Shows(ContactsSubTab.FriendsList));
            page.Save("empty");
        });

    [Theory]
    [InlineData(Phone)]
    [InlineData(Desktop)]
    public Task AFailure_ShowsAtOnce_InEveryTab_AndARetryReadsAgain(int width)
        => RunAsync(width, async page =>
        {
            page.Advance(210);
            page.Answer(ContactsSnapshot.Empty);
            await page.Opened.ConfigureAwait(true);
            page.Pump();

            Assert.All(s_tabs, tab => Assert.Equal(["failed"], page.Shows(tab)));
            page.NothingSaysNone();
            page.Show(ContactsSubTab.FriendsList);
            Button retry = page.Part<Button>("ContactsRetryButton");
            Assert.Equal(page.Vm.L.ConversationListRetry, retry.Content);
            if (width == Phone)
            {
                Assert.True(retry.Bounds.Height >= 44, $"The button is {retry.Bounds.Height} high.");
            }

            page.Save("failed");
        });

    // The blocks of a row lie where two friends of one letter do, and the search line stays where it is.
    [Theory]
    [InlineData(Phone)]
    [InlineData(Desktop)]
    public Task TheBlocks_StandAsFarApartAsTheRows_AndTheSearchLineDoesNotMove(int width)
        => RunAsync(width, async page =>
        {
            page.Advance(200);
            SkeletonRows skeleton = page.Part<SkeletonRows>("ContactsSkeleton");
            Assert.Equal(SkeletonKind.FriendRows, skeleton.Kind);
            double pitch = skeleton.Pitch;
            double blocksTop = skeleton.TranslatePoint(default, page.View)!.Value.Y;
            Point? search = SearchLine(page);
            Assert.Equal(width == Desktop, search is not null);
            Assert.Equal(
                AutomationLiveSetting.Polite,
                AutomationProperties.GetLiveSetting(page.Part<TextBlock>("ContactsLoading")));

            page.Answer(Friends(2));
            await page.Opened.ConfigureAwait(true);
            page.Advance(1000);
            ListBoxItem[] rows =
            [
                .. page.Part<ListBox>("FriendsListBox").GetVisualDescendants().OfType<ListBoxItem>()
                    .Where(static r => r.DataContext is FriendContactItemViewModel)
                    .OrderBy(static r => r.Bounds.Y),
            ];
            Assert.Equal(2, rows.Length);
            Assert.True(Math.Abs(rows[1].Bounds.Y - rows[0].Bounds.Y - pitch) <= 1, $"Rows {rows[1].Bounds.Y - rows[0].Bounds.Y} apart, blocks {pitch}.");
            Assert.Equal(search, SearchLine(page));
            double firstRow = rows[0].TranslatePoint(default, page.View)!.Value.Y;
            // The first block is where the first friend comes, under its letter.
            Assert.True(Math.Abs(firstRow - 2 - blocksTop) <= 1, $"Row at {firstRow - 2}, blocks at {blocksTop}.");
            page.Save("rows");
        });

    [Fact]
    public Task TheSearchLine_StaysWhenTheReadFails()
        => RunAsync(Desktop, async page =>
        {
            Point? search = SearchLine(page);
            page.Answer(ContactsSnapshot.Empty);
            await page.Opened.ConfigureAwait(true);
            page.Pump();

            _ = Assert.NotNull(search);
            Assert.Equal(search, SearchLine(page));
        });

    private static Point? SearchLine(ContactsPage page)
        => page.View.GetVisualDescendants().OfType<TextBox>()
            .Where(static box => box.IsEffectivelyVisible && box.FindAncestorOfType<Nx.UI.Components.Views.Contacts.FriendsTabView>() is not null)
            .Select(box => box.TranslatePoint(default, page.View))
            .SingleOrDefault();

    // One letter: the two rows follow each other in the list.
    private static ContactsSnapshot Friends(int count) => new()
    {
        Friends =
        [
            .. Enumerable.Range(1, count).Select(static i => new FriendContactItem
            {
                MemberId = Guid.Parse($"01930000-0000-7000-8000-0000000000f{i}"),
                DisplayName = $"An Mẫu {i}",
                Email = $"an{i}@example.test",
            }),
        ],
    };

    private static async Task RunAsync(int width, Func<ContactsPage, Task> test)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                EmptyListSession server = new();
                TaskCompletionSource<ContactsSnapshot> answer = new();
                _ = server.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(answer.Task);
                WorkspaceViewModel vm = server.Create(new LocalizationService { Locale = AppLocale.Vietnamese });
                await using (vm.ConfigureAwait(true))
                {
                    vm.SetCompactLayout(width == Phone);
                    Task opened = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts);
                    ContactsView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view });
                    Nx.UI.Tests.Timeline.PhoneRoom.AddTheme(window);
                    window.Show();
                    try
                    {
                        ContactsPage page = new(vm, view, window, server.Time, answer, opened, width);
                        page.Pump();
                        await test(page).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class ContactsPage(
        WorkspaceViewModel vm,
        ContactsView view,
        Window window,
        FakeTimeProvider time,
        TaskCompletionSource<ContactsSnapshot> answer,
        Task opened,
        int width)
    {
        public WorkspaceViewModel Vm { get; } = vm;

        public ContactsView View { get; } = view;

        public Task Opened { get; } = opened;

        public void Answer(ContactsSnapshot snapshot) => answer.SetResult(snapshot);

        public void Pump()
        {
            for (int i = 0; i < 8; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }

        public void Advance(int milliseconds)
        {
            time.Advance(TimeSpan.FromMilliseconds(milliseconds));
            this.Pump();
        }

        public void Show(ContactsSubTab tab)
        {
            this.Vm.Contacts.ActiveSubTab = tab;
            this.Pump();
        }

        public T Part<T>(string name)
            where T : Control
            => this.View.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);

        // What is seen of a tab, one word for each thing: a part that loads, a failure, a "none" text, rows.
        public List<string> Shows(ContactsSubTab tab)
        {
            this.Show(tab);
            LocalizationService text = this.Vm.L;
            string[] none =
                [text.ContactsFriendsNoneText, text.ContactsRequestsReceivedEmpty, text.ContactsRequestsSentEmpty, text.ContactsGroupInvitesEmpty];
            List<string> shown = [];
            foreach (TextBlock block in this.View.GetVisualDescendants().OfType<TextBlock>().Where(static b => b.IsEffectivelyVisible))
            {
                if (block.Name == "ContactsLoading")
                {
                    shown.Add("loading");
                }
                else if (block.Name == "ContactsLoadFailed")
                {
                    shown.Add("failed");
                }
                else if (none.Contains(block.Text))
                {
                    shown.Add("none");
                }
            }

            if (this.View.GetVisualDescendants().OfType<Control>()
                .Any(static c => c.IsEffectivelyVisible && c.DataContext is FriendContactItemViewModel))
            {
                shown.Add("rows");
            }

            return shown;
        }

        public void NothingSaysNone()
        {
            foreach (ContactsSubTab tab in s_tabs)
            {
                Assert.DoesNotContain("none", this.Shows(tab));
                Assert.DoesNotContain(
                    this.View.GetVisualDescendants().OfType<TextBlock>().Where(static b => b.IsEffectivelyVisible),
                    static b => b.Text?.Contains('0', StringComparison.Ordinal) == true);
            }
        }

        public void Save(string name)
        {
            this.Show(ContactsSubTab.FriendRequests);
            ViewPictures.Save(window, $"requests-{name}-{width}");
            this.Show(ContactsSubTab.FriendsList);
            ViewPictures.Save(window, $"contacts-{name}-{width}");
        }
    }
}
