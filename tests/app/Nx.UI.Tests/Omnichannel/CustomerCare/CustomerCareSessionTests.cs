// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Fakes;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.CustomerCare;

/// <summary>The card's client on a real session over a socket double: what is sent, and what reaches the rooms.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CustomerCareSessionTests
{
    private static readonly Guid s_deal = Guid.Parse("01930000-0000-7000-8000-00000000d301");
    private static readonly Guid s_stage = Guid.Parse("01930000-0000-7000-8000-00000000d302");
    private static readonly Guid s_task = Guid.Parse("01930000-0000-7000-8000-00000000d303");
    private const long Due = 1_800_000_000_000;

    [Fact]
    public async Task AConversationSnapshot_GivesTheRoomItsStepAndTaskTime()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            ConversationSnapshot snapshot = ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA);
            f.PushConversation(snapshot with { OpenDealStageId = s_stage, FollowUpDueAtUnixMs = Due });

            ConversationRoomItem room = await RoomAsync(f).ConfigureAwait(true);

            Assert.Equal(s_stage, room.OpenDealStageId);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Due), room.TaskDueUtc);
        }
    }

    [Fact]
    public async Task APushedDeal_MovesTheStepOfTheCustomersRooms_AndAMergedOneDoesNot()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Func<ConversationRoomItem> raised = Raised(f);
            Action<DealSnapshot> push = Pushed<Action<DealSnapshot>>(f.Socket.Deals);

            push(Deal(DealOutcome.Open, DealLostReason.None));
            Assert.Equal(s_stage, raised().OpenDealStageId);

            push(Deal(DealOutcome.Lost, DealLostReason.Merged));
            Assert.Equal(s_stage, raised().OpenDealStageId);

            push(Deal(DealOutcome.Won, DealLostReason.None));
            Assert.Equal(Guid.Empty, raised().OpenDealStageId);
        }
    }

    [Fact]
    public async Task APushedTaskChange_SetsAndClearsTheTaskTime()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Func<ConversationRoomItem> raised = Raised(f);
            Action<FollowUpChange> push = Pushed<Action<FollowUpChange>>(f.Socket.FollowUps, nameof(f.Socket.FollowUps.SubscribeFollowUpChanged));

            push(new FollowUpChange(ChannelSessionFixture.ContactA, OpenTask()));
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Due), raised().TaskDueUtc);

            push(new FollowUpChange(ChannelSessionFixture.ContactA, null));
            Assert.Null(raised().TaskDueUtc);
        }
    }

    [Fact]
    public async Task SettingAndFinishingATask_SendTheDraftAndTheVersion_AndTheRoomFollows()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Func<ConversationRoomItem> raised = Raised(f);
            Guid member = Guid.CreateVersion7();
            _ = f.Socket.FollowUps.SetFollowUpAsync(Arg.Any<Guid>(), Arg.Any<FollowUpDraft>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, OpenTask())));
            _ = f.Socket.FollowUps.FinishFollowUpAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<FollowUpDraft?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, null)));
            ICustomerCareClient care = f.Session.CustomerCareClient;

            CustomerTaskWriteOutcome set = await care.SetTaskAsync(
                ChannelSessionFixture.RoomA,
                new CustomerTaskDraft(FollowUpKind.Meet, "Mang báo giá", DateTimeOffset.FromUnixTimeMilliseconds(Due), member)).ConfigureAwait(true);

            _ = await f.Socket.FollowUps.Received(1).SetFollowUpAsync(
                ChannelSessionFixture.RoomA, new FollowUpDraft(FollowUpKind.Meet, "Mang báo giá", Due, member), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Due), raised().TaskDueUtc);

            _ = await care.FinishTaskAsync(set.Open!).ConfigureAwait(true);

            _ = await f.Socket.FollowUps.Received(1).FinishFollowUpAsync(s_task, 3, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Null(raised().TaskDueUtc);
        }
    }

    [Fact]
    public async Task ACustomerNamedAlone_HasTheirTaskSet_AndTheirNameRead()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            Guid contact = Guid.CreateVersion7();
            _ = f.Socket.FollowUps.SetContactFollowUpAsync(Arg.Any<Guid>(), Arg.Any<FollowUpDraft>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, OpenTask())));
            _ = f.Socket.ChannelContacts.GetChannelContactAsync(contact, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new GetChannelContactOutcome(OpStatus.Ok, new ChannelContactSnapshot(contact, "Chị Mai", string.Empty))));
            ICustomerCareClient care = f.Session.CustomerCareClient;

            CustomerTaskWriteOutcome set = await care.SetContactTaskAsync(
                contact, new CustomerTaskDraft(FollowUpKind.Meet, "Mang báo giá", DateTimeOffset.FromUnixTimeMilliseconds(Due), Guid.Empty)).ConfigureAwait(true);

            _ = await f.Socket.FollowUps.Received(1).SetContactFollowUpAsync(
                contact, new FollowUpDraft(FollowUpKind.Meet, "Mang báo giá", Due, Guid.Empty), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, set.Status);
            Assert.Equal((OpStatus.Ok, "Chị Mai"), await care.LoadCustomerNameAsync(contact).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ADealWrite_SendsWhatWasAsked_AndAppliesTheDealOfARefusal()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Func<ConversationRoomItem> raised = Raised(f);
            _ = f.Socket.Deals.MoveDealStageAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new DealWriteOutcome(OpStatus.Stale, Deal(DealOutcome.Open, DealLostReason.None))));

            CustomerDealWriteOutcome write = await f.Session.CustomerCareClient.MoveDealAsync(s_deal, 4, Guid.Empty).ConfigureAwait(true);

            _ = await f.Socket.Deals.Received(1).MoveDealStageAsync(s_deal, 4, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(OpStatus.Stale, write.Status);
            Assert.Equal(s_stage, write.Deal!.StageId);
            Assert.Equal(s_stage, raised().OpenDealStageId);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task WithoutTheRight_NothingIsSent(bool read, bool handle)
    {
        ChannelSessionFixture f = read ? ChannelSessionFixture.Create(OmnichannelPermissions.Read) : ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            ICustomerCareClient care = f.Session.CustomerCareClient;
            _ = f.Socket.Deals.GetContactDealsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ContactDealsOutcome(OpStatus.Ok, [])));

            Assert.Equal(read ? OpStatus.Ok : OpStatus.Forbidden, (await care.LoadDealsAsync(ChannelSessionFixture.ContactA).ConfigureAwait(true)).Status);
            Assert.Equal(handle ? OpStatus.Ok : OpStatus.Forbidden, (await care.OpenDealAsync(ChannelSessionFixture.ContactA, ChannelSessionFixture.RoomA, Guid.Empty).ConfigureAwait(true)).Status);
            Assert.Equal(
                OpStatus.Forbidden,
                (await care.SetTaskAsync(ChannelSessionFixture.RoomA, new CustomerTaskDraft(FollowUpKind.Call, string.Empty, DateTimeOffset.UnixEpoch, Guid.Empty)).ConfigureAwait(true)).Status);
            _ = await f.Socket.Deals.DidNotReceive().OpenDealAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.FollowUps.DidNotReceive().SetFollowUpAsync(Arg.Any<Guid>(), Arg.Any<FollowUpDraft>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            if (!read)
            {
                _ = await f.Socket.Deals.DidNotReceive().GetContactDealsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task TheCustomerList_AsksWhatWasChosen_AndBringsEveryRowAndItsPageKey()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            Guid member = Guid.Parse("01930000-0000-7000-8000-00000000d304");
            CustomerSnapshot lan = new(
                ChannelSessionFixture.ContactA, "Lan", ChannelSessionFixture.RoomA, ChannelKind.ZaloPersonal, [member], 0,
                Deal(DealOutcome.Open, DealLostReason.None), OpenTask() with { MemberId = member });
            CustomerSnapshot minh = lan with { DisplayName = "Minh", FollowUp = null, Deal = Deal(DealOutcome.Open, DealLostReason.None) with { ChangedAtUnixMs = 42 } };
            _ = f.Socket.Customers.ListCustomersAsync(Arg.Any<CustomerListQuery>(), Arg.Any<CustomerPageKey?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerListOutcome(OpStatus.Ok, [lan, minh], new CustomerPageKey(ChannelSessionFixture.ContactA, true, 7))));

            CustomerListPage page = await f.Session.CustomerCareClient.LoadCustomersAsync(
                new CustomerListRequest(DateTimeOffset.FromUnixTimeMilliseconds(Due), CustomerListFilter.Today, s_stage, true),
                new CustomerListKey(member, false, 9)).ConfigureAwait(true);

            _ = await f.Socket.Customers.Received(1).ListCustomersAsync(
                new CustomerListQuery(Due, CustomerListFilter.Today, s_stage, true), new CustomerPageKey(member, false, 9), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(new CustomerListKey(ChannelSessionFixture.ContactA, true, 7), page.Next);
            Assert.Equal(("Lan", ChannelSessionFixture.RoomA, ChannelKind.ZaloPersonal), (page.Customers[0].Name, page.Customers[0].ConversationId, page.Customers[0].Channel));
            Assert.Equal([member], page.Customers[0].AssigneeIds);
            Assert.Equal(member, page.Customers[0].Task!.MemberId);
            Assert.Equal(s_stage, page.Customers[0].Deal!.StageId);
            Assert.Equal(new CustomerListKey(ChannelSessionFixture.ContactA, true, Due), page.Customers[0].Key);
            Assert.Equal(new CustomerListKey(ChannelSessionFixture.ContactA, false, 42), page.Customers[1].Key);
        }
    }

    [Fact]
    public async Task TheCustomerTotals_AreThoseOfTheServer()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.Customers.GetCustomerTotalsAsync(true, Due, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CustomerTotalsOutcome(OpStatus.Ok, 9, 2, 3, 4, [new(s_stage, 5, 1000)], 0, 0, 0)));

            CustomerTotals totals = await f.Session.CustomerCareClient.LoadCustomerTotalsAsync(true, DateTimeOffset.FromUnixTimeMilliseconds(Due), Guid.Empty).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, 9, 2, 3, 4), (totals.Status, totals.All, totals.Overdue, totals.Today, totals.WithoutTask));
            Assert.Equal([new CustomerStageTotal(s_stage, 5, 1000)], totals.Stages);
        }
    }

    [Fact]
    public async Task WithoutTheRightToRead_TheListAndTotalsAreNotAsked()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            CustomerListPage page = await f.Session.CustomerCareClient.LoadCustomersAsync(
                new CustomerListRequest(DateTimeOffset.UnixEpoch, CustomerListFilter.All, Guid.Empty, false), null).ConfigureAwait(true);
            CustomerTotals totals = await f.Session.CustomerCareClient.LoadCustomerTotalsAsync(false, DateTimeOffset.UnixEpoch, Guid.Empty).ConfigureAwait(true);

            Assert.Equal((OpStatus.Forbidden, OpStatus.Forbidden), (page.Status, totals.Status));
            Assert.Empty(f.Socket.Customers.ReceivedCalls());
        }
    }

    [Fact]
    public async Task MemberNames_ComeFromTheDirectory()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            Guid member = Guid.Parse("01930000-0000-7000-8000-00000000d304");
            _ = f.Socket.Members.DirectoryPageAsync().ReturnsForAnyArgs(NameDirectory.Page((OpStatus.Ok, [new(member, "Trần Bảo", "bao@example.test")])));

            IReadOnlyDictionary<Guid, string> names = await f.Session.CustomerCareClient.LoadMemberNamesAsync([member]).ConfigureAwait(true);

            Assert.Equal("Trần Bảo", names[member]);
        }
    }

    private static ChannelSessionFixture Create()
        => ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

    private static DealSnapshot Deal(DealOutcome outcome, DealLostReason reason)
        => new(s_deal, ChannelSessionFixture.ContactA, s_stage, "Khóa học", 5_000_000, outcome, reason, Guid.Empty, Guid.Empty, 0, 0, 0, Guid.Empty, 5);

    private static FollowUpSnapshot OpenTask()
        => new(s_task, ChannelSessionFixture.ContactA, ChannelSessionFixture.RoomA, FollowUpKind.Meet, "Mang báo giá", Due, Guid.Empty, Guid.Empty, 0, 3, 0, Guid.Empty);

    private static TCallback Pushed<TCallback>(object client, string? method = null)
        => (TCallback)client.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == (method ?? "SubscribeDealChanged"))
            .GetArguments()[0]!;

    private static Func<ConversationRoomItem> Raised(ChannelSessionFixture f)
    {
        ConversationRoomItem? last = null;
        f.Session.OmnichannelConversationChanged += room => last = room;
        return () => last!;
    }

    private static async Task<ConversationRoomItem> RoomAsync(ChannelSessionFixture f)
        => (await f.Session.LoadCachedRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == ChannelSessionFixture.RoomA);
}
