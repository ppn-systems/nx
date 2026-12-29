// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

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

            CustomerTaskWrite set = await care.SetTaskAsync(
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
    public async Task ADealWrite_SendsWhatWasAsked_AndAppliesTheDealOfARefusal()
    {
        ChannelSessionFixture f = Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Func<ConversationRoomItem> raised = Raised(f);
            _ = f.Socket.Deals.MoveDealStageAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new DealWriteOutcome(OpStatus.Stale, Deal(DealOutcome.Open, DealLostReason.None))));

            CustomerDealWrite write = await f.Session.CustomerCareClient.MoveDealAsync(s_deal, 4, Guid.Empty).ConfigureAwait(true);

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
            Assert.Equal(handle ? OpStatus.Ok : OpStatus.Forbidden, (await care.OpenDealAsync(ChannelSessionFixture.ContactA, ChannelSessionFixture.RoomA).ConfigureAwait(true)).Status);
            Assert.Equal(
                OpStatus.Forbidden,
                (await care.SetTaskAsync(ChannelSessionFixture.RoomA, new CustomerTaskDraft(FollowUpKind.Call, string.Empty, DateTimeOffset.UnixEpoch, Guid.Empty)).ConfigureAwait(true)).Status);
            _ = await f.Socket.Deals.DidNotReceive().OpenDealAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.FollowUps.DidNotReceive().SetFollowUpAsync(Arg.Any<Guid>(), Arg.Any<FollowUpDraft>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            if (!read)
            {
                _ = await f.Socket.Deals.DidNotReceive().GetContactDealsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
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
