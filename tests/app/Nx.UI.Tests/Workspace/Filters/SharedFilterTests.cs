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

            owner.Assignee.Choices[0].SelectCommand.Execute(null);

            Assert.Equal((Guid.Empty, false), owner.Asked());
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

            owner.Dates.Choices[0].SelectCommand.Execute(null);
            Assert.Equal((0L, 0L), owner.Days());
            Assert.Equal((false, 0), (owner.Dates.IsRange, owner.Count()));
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheRightTakenWhileAMemberIsChosen_TakesTheMemberOutOfThePanel_AndTheQuestion(bool book)
        => this.RunAsync(book, async owner =>
        {
            UserControl panel = book ? new CustomerBookFilterView() : new InboxFilterPanelView();
            panel.DataContext = owner.Vm;
            Window window = new() { Width = 320, Height = 900, Content = panel };
            _ = window.Themed();
            window.Show();
            try
            {
                await ChooseMemberAsync(owner).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(["Tất cả", "Tôi", "Chưa ai", "Minh Anh"], Chips(panel));
                Assert.Equal((s_member, false), owner.Asked());

                OmnichannelPermissionSet less = OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
                _ = owner.Session.OmnichannelPermissions.Returns(less);
                owner.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(less);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(["Tất cả", "Tôi", "Chưa ai"], Chips(panel));
                Assert.Equal((Guid.Empty, false), owner.Asked());
                Assert.Equal(0, owner.Count());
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

        // With no filter the inbox asks nothing of its own: the conversation list shows what the device holds.
        public (Guid Member, bool Nobody) Asked()
        {
            if (this.IsBook)
            {
                return (this.Book.Requests[^1].Request.AssigneeMemberId, this.Book.Requests[^1].Request.Unassigned);
            }

            return this.Count() == 0 ? (Guid.Empty, false) : (this.Inbox.Reads[^1].Filter.AssigneeMemberId, this.Inbox.Reads[^1].Filter.Unassigned);
        }

        public (long From, long To) Days()
        {
            if (this.IsBook)
            {
                return (this.Book.Requests[^1].Request.AddedFromUnixMs, this.Book.Requests[^1].Request.AddedToUnixMs);
            }

            return this.Count() == 0 ? (0, 0) : (this.Inbox.Reads[^1].Filter.FromUnixMs, this.Inbox.Reads[^1].Filter.ToUnixMs);
        }
    }
}
