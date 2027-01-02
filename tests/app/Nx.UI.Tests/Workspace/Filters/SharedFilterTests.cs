// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Views.Customers.Book;
using Nx.UI.Components.Views.Filters;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Filters;
using Xunit;

namespace Nx.UI.Tests.Workspace.Filters;

/// <summary>
/// The filter of who is in charge and the filter of dates, through both lists that hold them: the customer inbox and the
/// book of all customers.
/// </summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SharedFilterTests
{
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-00000000f109");

    // The one conversation the server answers a filtered inbox with; the device holds another.
    private static readonly Guid s_found = Guid.Parse("01930000-0000-7000-8000-00000000f209");

    private readonly FakeInboxClient _inbox = new();
    private readonly FakeCustomerBook _book = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhoIsInCharge_ReachesTheQuestion_AndTheMemberIsNotAmongThem(bool book)
        => this.RunAsync(book, async owner =>
        {
            owner.Assignee.Choices[1].SelectCommand.Execute(null);
            Assert.Equal((ChannelSessionFixture.Me, false), owner.Asked());
            owner.Assignee.Choices[2].SelectCommand.Execute(null);
            Assert.Equal((Guid.Empty, true), owner.Asked());

            await ChooseMemberAsync(owner).ConfigureAwait(true);

            Assert.Equal((s_member, false), owner.Asked());
            Assert.Equal(("Minh Anh", true), (owner.Assignee.Choices[3].Text, owner.Assignee.Choices[3].IsSelected));
            Assert.False(owner.Assignee.IsPickingMember);
            Assert.Empty(owner.Assignee.Members);
            Assert.Equal(1, owner.Count());

            int reads = this._inbox.Reads.Count;

            owner.Assignee.Choices[0].SelectCommand.Execute(null);

            owner.AssertNarrowsNothing(reads);
            Assert.Equal(("Đồng nghiệp", 0), (owner.Assignee.Choices[3].Text, owner.Count()));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ThePeriods_AreAskedAsWholeDays(bool book)
        => this.RunAsync(book, owner =>
        {
            owner.Dates.Choices[1].SelectCommand.Execute(null);
            Assert.Equal((Unix("2026-12-18T00:00Z"), Unix("2026-12-19T00:00Z")), owner.Days());
            owner.Dates.Choices[2].SelectCommand.Execute(null);
            Assert.Equal((Unix("2026-12-12T00:00Z"), Unix("2026-12-19T00:00Z")), owner.Days());
            owner.Dates.Choices[3].SelectCommand.Execute(null);
            Assert.Equal((Unix("2026-11-19T00:00Z"), Unix("2026-12-19T00:00Z")), owner.Days());

            // A range with no day yet is no filter.
            owner.Dates.Choices[4].SelectCommand.Execute(null);
            Assert.Equal((true, 0), (owner.Dates.IsRange, owner.Count()));
            owner.Dates.FromDate = new DateTime(2026, 12, 10);
            Assert.Equal((Unix("2026-12-10T00:00Z"), 0L), owner.Days());
            owner.Dates.ToDate = new DateTime(2026, 12, 12);
            Assert.Equal((Unix("2026-12-10T00:00Z"), Unix("2026-12-13T00:00Z")), owner.Days());
            Assert.Equal(1, owner.Count());

            int reads = this._inbox.Reads.Count;
            owner.Dates.Choices[0].SelectCommand.Execute(null);
            owner.AssertNarrowsNothing(reads);
            Assert.Equal((false, 0), (owner.Dates.IsRange, owner.Count()));
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task TheRightTakenWhileAMemberIsChosen_TakesTheMemberOutOfThePanel_AndTheQuestion(bool book, bool today)
        => this.RunAsync(book, async owner =>
        {
            UserControl panel = book ? new CustomerBookFilterView() : new InboxFilterPanelView();
            panel.DataContext = owner.Vm;
            Window window = new() { Width = 320, Height = 900, Content = panel };
            _ = window.Themed();
            window.Show();
            try
            {
                if (today)
                {
                    owner.Dates.Choices[1].SelectCommand.Execute(null);
                }

                await ChooseMemberAsync(owner).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(["Tất cả", "Tôi", "Chưa ai", "Minh Anh"], Chips(panel));
                Assert.Equal((s_member, false), owner.Asked());

                // A long name is cut on the book's chip only.
                Assert.Equal(book ? 200 : double.PositiveInfinity, ChipText(panel, "Minh Anh").MaxWidth);
                int reads = this._inbox.Reads.Count;
                int requests = this._book.Requests.Count;

                OmnichannelPermissionSet less = OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
                _ = owner.Session.OmnichannelPermissions.Returns(less);
                owner.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(less);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(["Tất cả", "Tôi", "Chưa ai"], Chips(panel));
                Assert.Equal(today ? 1 : 0, owner.Count());
                if (!today)
                {
                    owner.AssertNarrowsNothing(reads);
                }
                else
                {
                    // The other filter stays, so the list asks again without the member. The book also reads again
                    // for the rows the right no longer shows.
                    Assert.True(book ? this._book.Requests.Count > requests : this._inbox.Reads.Count == reads + 1);
                    Assert.Equal((Guid.Empty, false), owner.Asked());
                    Assert.Equal((Unix("2026-12-18T00:00Z"), Unix("2026-12-19T00:00Z")), owner.Days());
                }
            }
            finally
            {
                window.Close();
            }
        });

    // The first words of a chip are enough: the inbox writes a count after "nobody".
    private static string[] Chips(Control panel)
        => [.. panel.GetVisualDescendants().OfType<AssigneeFilterView>().Single().FindControl<ItemsControl>("AssigneeChoices")!
            .GetVisualDescendants().OfType<Button>()
            .Where(static b => b.IsEffectivelyVisible)
            .Select(static b => ((FilterChoiceViewModel)b.DataContext!).Text.Split(" ·")[0])];

    private static TextBlock ChipText(Control panel, string text)
        => panel.GetVisualDescendants().OfType<AssigneeFilterView>().Single()
            .GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == text);

    private static async Task ChooseMemberAsync(Owner owner)
    {
        owner.Assignee.Choices[3].SelectCommand.Execute(null);
        await owner.Assignee.Search.Settled.ConfigureAwait(true);
        Assert.True(owner.Assignee.IsPickingMember);
        FilterChoiceViewModel only = Assert.Single(owner.Assignee.Members);
        Assert.Equal("Minh Anh", only.Text);
        only.SelectCommand.Execute(null);
    }

    private static long Unix(string utc)
        => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private async Task RunAsync(bool book, Func<Owner, Task> test)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                IWorkspaceSession session = ChannelVmFixture.CreateSession(
                    OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign]),
                    withConnection: true,
                    withAccess: true);
                this._inbox.Answer = static (_, _) => FakeInboxClient.Page(new ConversationRoomItem
                {
                    RoomId = s_found,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    Title = "khách tìm thấy",
                });
                _ = session.InboxClient.Returns(this._inbox);
                _ = session.CustomerBook.Returns(this._book);
                _ = session.CustomerCareClient.Returns(new FakeCustomerCareClient());
                DirectoryStub.Answers(
                    session,
                    [
                        new ConversationMemberItem { MemberId = ChannelSessionFixture.Me, DisplayName = "Tôi" },
                        new ConversationMemberItem { MemberId = s_member, DisplayName = "Minh Anh" },
                    ]);
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
                WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    if (book)
                    {
                        vm.Customers.ShowBookCommand.Execute(null);
                        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
                    }

                    await test(new Owner(book, vm, session, this._inbox, this._book)).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // One list with its filters, and what it last asked the server.
    private sealed record Owner(bool IsBook, WorkspaceViewModel Vm, IWorkspaceSession Session, FakeInboxClient Inbox, FakeCustomerBook Book)
    {
        public AssigneeFilterViewModel Assignee => this.IsBook ? this.Vm.CustomerBook.Assignee : this.Vm.ConversationList.Inbox.Assignee;

        public DateRangeFilter Dates => this.IsBook ? this.Vm.CustomerBook.Dates : this.Vm.ConversationList.Inbox.Dates;

        public int Count() => this.IsBook ? this.Vm.CustomerBook.ChoiceCount : this.Vm.ConversationList.Inbox.ChoiceCount;

        public (Guid Member, bool Nobody) Asked()
        {
            if (this.IsBook)
            {
                return (this.Book.Requests[^1].Request.AssigneeMemberId, this.Book.Requests[^1].Request.Unassigned);
            }

            return (this.Inbox.Reads[^1].Filter.AssigneeMemberId, this.Inbox.Reads[^1].Filter.Unassigned);
        }

        public (long From, long To) Days()
        {
            if (this.IsBook)
            {
                return (this.Book.Requests[^1].Request.AddedFromUnixMs, this.Book.Requests[^1].Request.AddedToUnixMs);
            }

            return (this.Inbox.Reads[^1].Filter.FromUnixMs, this.Inbox.Reads[^1].Filter.ToUnixMs);
        }

        // With no filter left the book asks for everyone; the inbox asks nothing and lists what the device holds.
        public void AssertNarrowsNothing(int inboxReads)
        {
            if (this.IsBook)
            {
                Assert.Equal((Guid.Empty, false), this.Asked());
                Assert.Equal((0L, 0L), this.Days());
                return;
            }

            Assert.Equal(inboxReads, this.Inbox.Reads.Count);
            Assert.Equal([ChannelVmFixture.Room], this.Vm.ConversationList.Conversations.Select(static c => c.RoomId));
        }
    }
}
