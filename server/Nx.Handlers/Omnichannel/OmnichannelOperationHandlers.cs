// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Operations.C2S;
using Nx.Contracts.Omnichannel.Operations.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles extended omnichannel platform operations and outbound typing (<c>0x4122–0x4128</c>).
/// </summary>
[PacketHandler("Nx.Omnichannel.Operations")]
public sealed class OmnichannelOperationHandlers
{
    private readonly IChannelOperationService _operations;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelOperationHandlers(IChannelOperationService operations, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(registry);
        _operations = operations;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4122</c>. Queues an account-level channel operation.</summary>
    [PacketOpcode(OmnichannelOpCode.RunChannelAccountOperation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleRunChannelAccountOperationAsync(IPacketContext<RunChannelAccountOperation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        RunAccountOperationInput input = ReadAccountInput(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_operations, input),
            static (rc, state, ct) => state._operations.RunAccountOperationAsync(rc, state.input, ct),
            static (RunChannelAccountOperationReply reply, ChannelOperationOutcome state) =>
            {
                reply.Status = state.Status;
                reply.CommandId = state.CommandId;
                reply.State = state.State;
                reply.SummaryCode = state.SummaryCode;
                reply.TextResult = state.TextResult;
                reply.NumberResult = state.NumberResult;
                reply.AccountId = state.AccountId;
                reply.FailureReason = state.FailureReason;
                reply.Items = MapItems(state.Items);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4124</c>. Queues a workspace-level channel operation.</summary>
    [PacketOpcode(OmnichannelOpCode.RunChannelWorkspaceOperation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead, "Read-only operations require read permission; mutating operations require handle permission inside ChannelOperationService.")]
    public ValueTask HandleRunChannelWorkspaceOperationAsync(IPacketContext<RunChannelWorkspaceOperation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        RunWorkspaceOperationInput input = ReadWorkspaceInput(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_operations, input),
            static (rc, state, ct) => state._operations.RunWorkspaceOperationAsync(rc, state.input, ct),
            static (RunChannelWorkspaceOperationReply reply, ChannelOperationOutcome state) =>
            {
                reply.Status = state.Status;
                reply.CommandId = state.CommandId;
                reply.State = state.State;
                reply.SummaryCode = state.SummaryCode;
                reply.TextResult = state.TextResult;
                reply.NumberResult = state.NumberResult;
                reply.AccountId = state.AccountId;
                reply.FailureReason = state.FailureReason;
                reply.Items = MapItems(state.Items);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4126</c>. Fetches the current status or result of a queued channel operation.</summary>
    [PacketOpcode(OmnichannelOpCode.GetChannelOperationResult)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead, "Account operations require OmnichannelChannelAccountManage and workspace operations require OmnichannelConversationRead inside ChannelOperationService.")]
    public ValueTask HandleGetChannelOperationResultAsync(IPacketContext<GetChannelOperationResult> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid commandId = context.Packet.CommandId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_operations, commandId),
            static (rc, state, ct) => state._operations.GetOperationResultAsync(rc, state.commandId, ct),
            static (GetChannelOperationResultReply reply, ChannelOperationOutcome state) =>
            {
                reply.Status = state.Status;
                reply.CommandId = state.CommandId;
                reply.State = state.State;
                reply.SummaryCode = state.SummaryCode;
                reply.TextResult = state.TextResult;
                reply.NumberResult = state.NumberResult;
                reply.AccountId = state.AccountId;
                reply.FailureReason = state.FailureReason;
                reply.Items = MapItems(state.Items);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4128</c>. Sends an outbound typing indicator for an omnichannel conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.SendConversationTyping)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSendConversationTypingAsync(IPacketContext<SendConversationTyping> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        bool isTyping = context.Packet.IsTyping;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_operations, conversationId, isTyping),
            static (rc, state, ct) => state._operations.SendConversationTypingAsync(rc, state.conversationId, state.isTyping, ct));
    }

    private static RunAccountOperationInput ReadAccountInput(RunChannelAccountOperation packet)
        => new(
            packet.ChannelAccountId,
            packet.Kind,
            packet.TargetId,
            packet.SecondaryValue,
            packet.TextValue,
            packet.NumberValue,
            packet.FlagValue,
            packet.AttachmentObjectId,
            CopyItems(packet.Items));

    private static RunWorkspaceOperationInput ReadWorkspaceInput(RunChannelWorkspaceOperation packet)
        => new(
            packet.ConversationId,
            packet.ChannelAccountId,
            packet.MessageId,
            packet.Kind,
            packet.TargetId,
            packet.SecondaryValue,
            packet.TextValue,
            packet.NumberValue,
            packet.SecondNumberValue,
            packet.FlagValue,
            packet.AttachmentObjectId,
            CopyItems(packet.Items));

    private static string[] CopyItems(string[] items)
        => items.Length == 0 ? [] : [.. items];

    private static ChannelOperationItemWire[] MapItems(IReadOnlyList<ChannelOperationItemResult> items)
    {
        if (items.Count == 0)
        {
            return [];
        }

        ChannelOperationItemWire[] wires = new ChannelOperationItemWire[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            ChannelOperationItemResult item = items[i];
            wires[i] = new ChannelOperationItemWire
            {
                Id = item.Id,
                SecondaryId = item.SecondaryId,
                Title = item.Title,
                Subtitle = item.Subtitle,
                Detail = item.Detail,
                Badge = item.Badge,
                Count = item.Count,
                TimestampUnixMs = item.TimestampUnixMs,
                Enabled = item.Enabled,
            };
        }

        return wires;
    }
}
