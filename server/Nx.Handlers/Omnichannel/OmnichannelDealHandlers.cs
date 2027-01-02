// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals.C2S;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Deals;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles deal packets (<c>0x40A0–0x40AD</c>) and pipeline packets (<c>0x4100–0x4107</c>). Reading needs
/// <c>omnichannel.conversation.read</c>, writing a deal <c>omnichannel.conversation.handle</c>, making a pipeline the default
/// <c>omnichannel.conversation.assign</c>. A change of steps or pipelines needs more than reading, which depends on whose
/// pipeline it is: the service of pipelines decides.
/// Both services re-check the permission for every request, and that of deals the sight of the contact.
/// </summary>
[PacketHandler("Nx.OmnichannelDeals")]
public sealed class OmnichannelDealHandlers
{
    private readonly IDealService _deals;
    private readonly IDealPipelineService _pipelines;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelDealHandlers(IDealService deals, IDealPipelineService pipelines, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(registry);
        _deals = deals;
        _pipelines = pipelines;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40A0</c>. Lists the steps.</summary>
    [PacketOpcode(OmnichannelOpCode.ListDealStages)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListDealStagesAsync(IPacketContext<ListDealStages> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        bool includeArchived = context.Packet.IncludeArchived;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_pipelines, includeArchived),
            static (rc, state, ct) => state._pipelines.ListStagesAsync(rc, state.includeArchived, ct),
            static (ListDealStagesReply reply, DealStageListResult state) =>
            {
                reply.Status = state.Status;
                reply.Stages = OmnichannelWireMapper.ToWire(state.Stages);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40A2</c>. Creates or updates a step.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertDealStage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleUpsertDealStageAsync(IPacketContext<UpsertDealStage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid stageId = context.Packet.StageId;
        string name = context.Packet.Name;
        uint colorArgb = context.Packet.ColorArgb;
        Guid pipelineId = context.Packet.PipelineId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_pipelines, stageId, pipelineId, name, colorArgb),
            static (rc, state, ct) => state._pipelines.UpsertStageAsync(rc, state.stageId, state.pipelineId, state.name, state.colorArgb, ct),
            static (UpsertDealStageReply reply, DealStageUpsertOutcome state) =>
            {
                reply.Status = state.Status;
                reply.StageId = state.StageId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40A4</c>. Archives or restores a step.</summary>
    [PacketOpcode(OmnichannelOpCode.ArchiveDealStage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleArchiveDealStageAsync(IPacketContext<ArchiveDealStage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid stageId = context.Packet.StageId;
        bool archived = context.Packet.Archived;
        Guid moveToStageId = context.Packet.MoveToStageId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_pipelines, stageId, archived, moveToStageId),
            static (rc, state, ct) => state._pipelines.SetStageArchivedAsync(rc, state.stageId, state.archived, state.moveToStageId, ct));
    }

    /// <summary>Opcode <c>0x40A5</c>. Puts the steps in a new order.</summary>
    [PacketOpcode(OmnichannelOpCode.ReorderDealStages)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleReorderDealStagesAsync(IPacketContext<ReorderDealStages> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid[] stageIds = context.Packet.StageIds ?? [];
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_pipelines, stageIds),
            static (rc, state, ct) => state._pipelines.ReorderStagesAsync(rc, state.stageIds, ct));
    }

    /// <summary>Opcode <c>0x40A6</c>. Lists the deals of one contact.</summary>
    [PacketOpcode(OmnichannelOpCode.GetContactDeals)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleGetContactDealsAsync(IPacketContext<GetContactDeals> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_deals, contactId),
            static (rc, state, ct) => state._deals.GetContactDealsAsync(rc, state.contactId, ct),
            static (GetContactDealsReply reply, DealListResult state) =>
            {
                reply.Status = state.Status;
                reply.Deals = OmnichannelWireMapper.ToWire(state.Deals);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40A8</c>. Opens a deal.</summary>
    [PacketOpcode(OmnichannelOpCode.OpenDeal)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleOpenDealAsync(IPacketContext<OpenDeal> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        Guid conversationId = context.Packet.ConversationId;
        Guid pipelineId = context.Packet.PipelineId;
        return this.ReplyWithDealAsync(
            context,
            (_deals, contactId, conversationId, pipelineId),
            static (rc, state, ct) => state._deals.OpenAsync(rc, state.contactId, state.conversationId, state.pipelineId, ct));
    }

    /// <summary>Opcode <c>0x40AA</c>. Writes the need and the amount.</summary>
    [PacketOpcode(OmnichannelOpCode.UpdateDeal)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleUpdateDealAsync(IPacketContext<UpdateDeal> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid dealId = context.Packet.DealId;
        long version = context.Packet.Version;
        string need = context.Packet.Need;
        long? amount = ToAmount(context.Packet.Amount);
        return this.ReplyWithDealAsync(
            context,
            (_deals, dealId, version, need, amount),
            static (rc, state, ct) => state._deals.UpdateAsync(rc, state.dealId, state.version, state.need, state.amount, ct));
    }

    /// <summary>Opcode <c>0x40AB</c>. Moves a deal to another step.</summary>
    [PacketOpcode(OmnichannelOpCode.MoveDealStage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleMoveDealStageAsync(IPacketContext<MoveDealStage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid dealId = context.Packet.DealId;
        long version = context.Packet.Version;
        Guid stageId = context.Packet.StageId;
        return this.ReplyWithDealAsync(
            context,
            (_deals, dealId, version, stageId),
            static (rc, state, ct) => state._deals.MoveAsync(rc, state.dealId, state.version, state.stageId, ct));
    }

    /// <summary>Opcode <c>0x40AC</c>. Closes a deal as won or lost.</summary>
    [PacketOpcode(OmnichannelOpCode.CloseDeal)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleCloseDealAsync(IPacketContext<CloseDeal> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        CloseDeal packet = context.Packet;
        Guid dealId = packet.DealId;
        long version = packet.Version;
        Nx.Contracts.Omnichannel.Deals.DealOutcome outcome = packet.Outcome;
        long? amount = ToAmount(packet.Amount);
        Nx.Contracts.Omnichannel.Deals.DealLostReason lostReason = packet.LostReason;
        return this.ReplyWithDealAsync(
            context,
            (_deals, dealId, version, outcome, amount, lostReason),
            static (rc, state, ct) => state._deals.CloseAsync(rc, state.dealId, state.version, state.outcome, state.amount, state.lostReason, ct));
    }

    /// <summary>Opcode <c>0x40AD</c>. Opens a closed deal again.</summary>
    [PacketOpcode(OmnichannelOpCode.ReopenDeal)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleReopenDealAsync(IPacketContext<ReopenDeal> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid dealId = context.Packet.DealId;
        long version = context.Packet.Version;
        return this.ReplyWithDealAsync(
            context,
            (_deals, dealId, version),
            static (rc, state, ct) => state._deals.ReopenAsync(rc, state.dealId, state.version, ct));
    }

    /// <summary>Opcode <c>0x4100</c>. Lists the pipelines.</summary>
    [PacketOpcode(OmnichannelOpCode.ListDealPipelines)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListDealPipelinesAsync(IPacketContext<ListDealPipelines> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        bool includeArchived = context.Packet.IncludeArchived;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_pipelines, includeArchived),
            static (rc, state, ct) => state._pipelines.ListPipelinesAsync(rc, state.includeArchived, ct),
            static (ListDealPipelinesReply reply, DealPipelineListResult state) =>
            {
                reply.Status = state.Status;
                reply.Pipelines = OmnichannelWireMapper.ToWire(state.Pipelines);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4102</c>. Creates or changes a pipeline.</summary>
    [PacketOpcode(OmnichannelOpCode.UpsertDealPipeline)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleUpsertDealPipelineAsync(IPacketContext<UpsertDealPipeline> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        UpsertDealPipeline packet = context.Packet;
        (Guid Id, string Name, bool Personal, bool Everybody, Guid[] Members) draft =
            (packet.PipelineId, packet.Name, packet.Personal, packet.ForEverybody, packet.MemberIds ?? []);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_pipelines, draft),
            static (rc, state, ct) => state._pipelines.UpsertPipelineAsync(rc, Read(state.draft), ct),
            static (UpsertDealPipelineReply reply, DealPipelineUpsertOutcome state) =>
            {
                reply.Status = state.Status;
                reply.PipelineId = state.PipelineId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4104</c>. Archives or restores a pipeline.</summary>
    [PacketOpcode(OmnichannelOpCode.ArchiveDealPipeline)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleArchiveDealPipelineAsync(IPacketContext<ArchiveDealPipeline> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid pipelineId = context.Packet.PipelineId;
        bool archived = context.Packet.Archived;
        Guid moveToStageId = context.Packet.MoveToStageId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_pipelines, pipelineId, archived, moveToStageId),
            static (rc, state, ct) => state._pipelines.SetPipelineArchivedAsync(rc, state.pipelineId, state.archived, state.moveToStageId, ct),
            static (ArchiveDealPipelineReply reply, OpStatus status) => reply.Status = status,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4106</c>. Makes a pipeline the default one.</summary>
    [PacketOpcode(OmnichannelOpCode.SetDefaultDealPipeline)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationAssign)]
    public ValueTask HandleSetDefaultDealPipelineAsync(IPacketContext<SetDefaultDealPipeline> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid pipelineId = context.Packet.PipelineId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_pipelines, pipelineId),
            static (rc, state, ct) => state._pipelines.SetDefaultPipelineAsync(rc, state.pipelineId, ct));
    }

    /// <summary>Opcode <c>0x4107</c>. Puts the shared pipelines, or the caller's own, in a new order.</summary>
    [PacketOpcode(OmnichannelOpCode.ReorderDealPipelines)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleReorderDealPipelinesAsync(IPacketContext<ReorderDealPipelines> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid[] pipelineIds = context.Packet.PipelineIds ?? [];
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_pipelines, pipelineIds),
            static (rc, state, ct) => state._pipelines.ReorderPipelinesAsync(rc, state.pipelineIds, ct));
    }

    private static DealPipelineDraft Read((Guid Id, string Name, bool Personal, bool Everybody, Guid[] Members) draft)
        => new(draft.Id, draft.Name, draft.Personal, draft.Everybody, draft.Members);

    // The wire says "no amount" with a sentinel; any other negative number stays and is refused by the service.
    private static long? ToAmount(long wire) => wire == Nx.Contracts.Omnichannel.Deals.DealWire.NoAmount ? null : wire;

    private ValueTask ReplyWithDealAsync<TRequest, TState>(
        IPacketContext<TRequest> context,
        TState state,
        Func<RequestContext, TState, CancellationToken, Task<DealMutationResult>> write)
        where TRequest : class, Nalix.Abstractions.Networking.Packets.IPacket
        => PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            state,
            write,
            static (DealWriteReply reply, DealMutationResult result) =>
            {
                reply.Status = result.Status;
                reply.Deals = result.Deal is { } deal ? [OmnichannelWireMapper.ToWire(deal)] : [];
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
}
