// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Deals.C2S;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

/// <summary>Each call of the deal client sends its own packet with the caller's values and maps its reply.</summary>
public sealed class DealSocketClientTests
{
    private static readonly Guid s_deal = Guid.CreateVersion7();
    private static readonly Guid s_contact = Guid.CreateVersion7();
    private static readonly Guid s_stage = Guid.CreateVersion7();

    [Fact]
    public async Task Stages_AreListedUpsertedArchivedAndReordered()
    {
        Channel channel = new();
        DealSocketClient client = new(channel);
        using ListDealStagesReply list = new()
        {
            Status = OpStatus.Ok,
            Stages = [new DealStageWire { StageId = s_stage, Name = "Mới", ColorArgb = 5, SortOrder = 2, IsArchived = true }],
        };
        channel.Reply = list;

        ListDealStagesOutcome listed = await client.ListDealStagesAsync(true);

        Assert.True(Assert.IsType<ListDealStages>(channel.Sent).IncludeArchived);
        Assert.Equal(new DealStageSnapshot(s_stage, "Mới", 5, 2, true), Assert.Single(listed.Stages));

        using UpsertDealStageReply upserted = new() { Status = OpStatus.Conflict, StageId = s_stage };
        channel.Reply = upserted;
        Assert.Equal(new UpsertDealStageOutcome(OpStatus.Conflict, s_stage), await client.UpsertDealStageAsync(s_stage, "Báo giá", 7));
        UpsertDealStage upsert = Assert.IsType<UpsertDealStage>(channel.Sent);
        Assert.Equal((s_stage, "Báo giá", 7u), (upsert.StageId, upsert.Name, upsert.ColorArgb));

        Guid target = Guid.CreateVersion7();
        _ = await client.ArchiveDealStageAsync(s_stage, true, target);
        ArchiveDealStage archive = Assert.IsType<ArchiveDealStage>(channel.Sent);
        Assert.Equal((s_stage, true, target), (archive.StageId, archive.Archived, archive.MoveToStageId));

        _ = await client.ReorderDealStagesAsync([target, s_stage]);
        Assert.Equal([target, s_stage], Assert.IsType<ReorderDealStages>(channel.Sent).StageIds);
    }

    [Fact]
    public async Task TheDealsOfAContact_AreMapped_WithAndWithoutAnAmount()
    {
        Channel channel = new();
        using GetContactDealsReply reply = new() { Status = OpStatus.Ok, Deals = [Wire(DealWire.NoAmount), Wire(0)] };
        channel.Reply = reply;

        ContactDealsOutcome outcome = await new DealSocketClient(channel).GetContactDealsAsync(s_contact);

        Assert.Equal(s_contact, Assert.IsType<GetContactDeals>(channel.Sent).ContactId);
        Assert.Collection(outcome.Deals, static d => Assert.Null(d.Amount), static d => Assert.Equal(0L, d.Amount));
        Assert.Equal((s_deal, s_contact, s_stage, "Cần", 3L), (outcome.Deals[0].DealId, outcome.Deals[0].ContactId, outcome.Deals[0].StageId, outcome.Deals[0].Need, outcome.Deals[0].Version));
    }

    [Fact]
    public async Task EveryWrite_SendsItsPacket_AndReturnsTheDealOfTheReply()
    {
        Channel channel = new();
        DealSocketClient client = new(channel);
        using DealWriteReply reply = new() { Status = OpStatus.Stale, Deals = [Wire(9)] };
        channel.Reply = reply;
        Guid conversation = Guid.CreateVersion7();

        DealWriteOutcome opened = await client.OpenDealAsync(s_contact, conversation);
        OpenDeal open = Assert.IsType<OpenDeal>(channel.Sent);
        Assert.Equal((s_contact, conversation), (open.ContactId, open.ConversationId));
        Assert.Equal((OpStatus.Stale, s_deal), (opened.Status, opened.Deal!.DealId));

        _ = await client.UpdateDealAsync(s_deal, 4, "Học", null);
        UpdateDeal update = Assert.IsType<UpdateDeal>(channel.Sent);
        Assert.Equal((s_deal, 4L, "Học", DealWire.NoAmount), (update.DealId, update.Version, update.Need, update.Amount));

        _ = await client.MoveDealStageAsync(s_deal, 5, s_stage);
        MoveDealStage move = Assert.IsType<MoveDealStage>(channel.Sent);
        Assert.Equal((s_deal, 5L, s_stage), (move.DealId, move.Version, move.StageId));

        _ = await client.CloseDealAsWonAsync(s_deal, 6, 100);
        CloseDeal won = Assert.IsType<CloseDeal>(channel.Sent);
        Assert.Equal((s_deal, 6L, DealOutcome.Won, 100L, DealLostReason.None), (won.DealId, won.Version, won.Outcome, won.Amount, won.LostReason));

        _ = await client.CloseDealAsLostAsync(s_deal, 7, DealLostReason.NotNow);
        CloseDeal lost = Assert.IsType<CloseDeal>(channel.Sent);
        Assert.Equal((DealOutcome.Lost, DealWire.NoAmount, DealLostReason.NotNow), (lost.Outcome, lost.Amount, lost.LostReason));

        _ = await client.ReopenDealAsync(s_deal, 8);
        ReopenDeal reopen = Assert.IsType<ReopenDeal>(channel.Sent);
        Assert.Equal((s_deal, 8L), (reopen.DealId, reopen.Version));

        using DealWriteReply none = new() { Status = OpStatus.NotFound, Deals = [] };
        channel.Reply = none;
        Assert.Equal(new DealWriteOutcome(OpStatus.NotFound, null), await client.ReopenDealAsync(s_deal, 8));
    }

    [Fact]
    public void Events_ReachTheirSubscribers()
    {
        Channel channel = new();
        DealSocketClient client = new(channel);
        DealSnapshot? deal = null;
        IReadOnlyList<DealStageSnapshot>? stages = null;

        using IDisposable first = client.SubscribeDealChanged(d => deal = d);
        using (DealChangedEvent changed = new() { Deal = Wire(1) })
        {
            channel.Push(changed);
        }

        using IDisposable second = client.SubscribeDealStagesChanged(s => stages = s);
        using (DealStagesChangedEvent steps = new() { Stages = [new DealStageWire { StageId = s_stage, Name = "A" }] })
        {
            channel.Push(steps);
        }

        Assert.Equal(s_deal, deal!.DealId);
        Assert.Equal(s_stage, Assert.Single(stages!).StageId);
    }

    [Fact]
    public void AConversation_CarriesTheStepOfItsOpenDeal()
        => Assert.Equal(s_stage, ConversationSocketClient.CopyConversation(new ConversationWire { OpenDealStageId = s_stage }).OpenDealStageId);

    [Fact]
    public async Task TheSession_HandsOutADealClient()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("ws://127.0.0.1:1/ws/"),
            ServerPublicKeyHex = new string('1', 64),
            Platform = ClientPlatform.Windows,
            Build = "test-deals",
        });
        await using (session.ConfigureAwait(true))
        {
            _ = Assert.IsType<DealSocketClient>(session.Deals);
        }
    }

    private static DealWire Wire(long amount)
        => new() { DealId = s_deal, ContactId = s_contact, StageId = s_stage, Need = "Cần", Amount = amount, Version = 3 };

    // Records the request a client builds and answers with the reply the test set.
    private sealed class Channel : ISocketRequestChannel
    {
        private readonly Dictionary<Type, Delegate> _subscribers = [];

        public object? Reply { get; set; }

        public object? Sent { get; private set; }

        public void Push<TPacket>(TPacket packet)
            where TPacket : class
            => ((Action<TPacket>)_subscribers[typeof(TPacket)])(packet);

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => throw new NotSupportedException();

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 10_000)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        {
            TRequest request = new();
            populate(request);
            this.Sent = request;
            return Task.FromResult(OpStatus.Ok);
        }

        public Task<TResult> RequestPooledAsync<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
            TResult>(
            Action<TRequest> populate,
            Func<TReply, TResult> map,
            CancellationToken ct,
            RequestRetryMode retry = RequestRetryMode.None)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
        {
            TRequest request = new();
            populate(request);
            this.Sent = request;
            return Task.FromResult(map((TReply)this.Reply!));
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
        {
            _subscribers[typeof(TPacket)] = callback;
            return new CancellationTokenSource();
        }

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated()
        {
        }
    }
}
