// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using WireChannelAccountState = Nx.Contracts.Omnichannel.ChannelAccountState;
using WireChannelKind = Nx.Contracts.Omnichannel.ChannelKind;
using WireDeliveryState = Nx.Contracts.Omnichannel.OmniDeliveryState;
using WireDirection = Nx.Contracts.Omnichannel.OmniMessageDirection;
using WireQrStatus = Nx.Contracts.Omnichannel.ZaloQrLoginStatus;

namespace Nx.Handlers.Internal;

/// <summary>
/// Domain-to-wire and wire-to-domain mappers for omnichannel packets and pushes. Session material,
/// external account uids, proxy URLs and phone numbers are never copied onto wire types; fields appended
/// by later contracts are left at their defaults.
/// </summary>
internal static class OmnichannelWireMapper
{
    public static ConversationState ToDomainState(OmniConversationState state)
        => state switch
        {
            OmniConversationState.Open => ConversationState.Open,
            OmniConversationState.Pending => ConversationState.Pending,
            OmniConversationState.Resolved => ConversationState.Resolved,
            _ => 0,
        };

    public static OmniConversationState ToWireState(ConversationState state)
        => state switch
        {
            ConversationState.Pending => OmniConversationState.Pending,
            ConversationState.Resolved => OmniConversationState.Resolved,
            ConversationState.Open => OmniConversationState.Open,
            _ => OmniConversationState.Open,
        };

    public static WireChannelKind ToWireKind(Nx.Domain.Omnichannel.ChannelKind kind)
        => kind == Nx.Domain.Omnichannel.ChannelKind.FacebookPage ? WireChannelKind.FacebookPage : WireChannelKind.ZaloPersonal;

    public static WireChannelAccountState ToWireAccountState(Nx.Domain.Omnichannel.ChannelAccountState state)
        => state switch
        {
            Nx.Domain.Omnichannel.ChannelAccountState.Active => WireChannelAccountState.Active,
            Nx.Domain.Omnichannel.ChannelAccountState.Degraded => WireChannelAccountState.Degraded,
            Nx.Domain.Omnichannel.ChannelAccountState.NeedsRelogin => WireChannelAccountState.NeedsRelogin,
            Nx.Domain.Omnichannel.ChannelAccountState.Disabled => WireChannelAccountState.Disabled,
            Nx.Domain.Omnichannel.ChannelAccountState.Connecting => WireChannelAccountState.Connecting,
            _ => WireChannelAccountState.Connecting,
        };

    public static WireQrStatus ToWireQrStatus(ZaloQrLoginProgress progress)
        => progress switch
        {
            ZaloQrLoginProgress.Pending => WireQrStatus.Pending,
            ZaloQrLoginProgress.Scanned => WireQrStatus.Scanned,
            ZaloQrLoginProgress.Connected => WireQrStatus.Connected,
            ZaloQrLoginProgress.Expired => WireQrStatus.Expired,
            ZaloQrLoginProgress.Declined => WireQrStatus.Declined,
            ZaloQrLoginProgress.Failed => WireQrStatus.Failed,
            ZaloQrLoginProgress.NotFound => WireQrStatus.NotFound,
            ZaloQrLoginProgress.Cancelled => WireQrStatus.Cancelled,
            ZaloQrLoginProgress.Starting => WireQrStatus.Starting,
            _ => WireQrStatus.Starting,
        };

    public static SendOmniReplyCommand ToSendReplyCommand(Nx.Contracts.Omnichannel.C2S.SendOmniReply packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return new SendOmniReplyCommand(packet.ConversationId, packet.ClientMessageId, packet.Body, packet.AttachmentObjectId);
    }

    public static ChannelAccountWire ToWire(ChannelAccountRecord account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new ChannelAccountWire
        {
            ChannelAccountId = account.Id,
            Kind = ToWireKind(account.Kind),
            DisplayName = account.DisplayName,
            State = ToWireAccountState(account.State),
            StateReason = account.StateReason,
            LastConnectedAtUnixMs = account.LastConnectedAt?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    public static ChannelAccountWire[] ToWire(IReadOnlyList<ChannelAccountRecord> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ChannelAccountWire[] result = new ChannelAccountWire[accounts.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(accounts[i]);
        }

        return result;
    }

    public static OmniMessageWire ToWire(OmniMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new OmniMessageWire
        {
            MessageId = message.Id,
            ConversationId = message.ConversationId,
            Seq = message.Seq,
            Direction = message.Direction switch
            {
                Nx.Domain.Omnichannel.OmniMessageDirection.Outbound => WireDirection.Outbound,
                Nx.Domain.Omnichannel.OmniMessageDirection.InternalNote => WireDirection.InternalNote,
                Nx.Domain.Omnichannel.OmniMessageDirection.Inbound => WireDirection.Inbound,
                _ => WireDirection.Inbound,
            },
            SenderMemberId = message.SenderMemberId ?? Guid.Empty,
            ClientMessageId = message.ClientMessageId ?? Guid.Empty,
            Body = message.Body,
            AttachmentObjectId = message.AttachmentObjectId ?? Guid.Empty,
            AttachmentFileName = message.AttachmentFileName,
            AttachmentContentType = message.AttachmentContentType,
            AttachmentSizeBytes = message.AttachmentSizeBytes,
            DeliveryState = message.DeliveryState switch
            {
                Nx.Domain.Omnichannel.OmniDeliveryState.Pending => WireDeliveryState.Pending,
                Nx.Domain.Omnichannel.OmniDeliveryState.Sent => WireDeliveryState.Sent,
                Nx.Domain.Omnichannel.OmniDeliveryState.Failed => WireDeliveryState.Failed,
                Nx.Domain.Omnichannel.OmniDeliveryState.None => WireDeliveryState.None,
                _ => WireDeliveryState.None,
            },
            CreatedAtUnixMs = message.CreatedAt.ToUnixTimeMilliseconds(),
        };
    }

    public static OmniMessageWire[] ToWire(IReadOnlyList<OmniMessageRecord> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        OmniMessageWire[] result = new OmniMessageWire[messages.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(messages[i]);
        }

        return result;
    }

    public static OmniConversationWire ToWire(OmniConversationSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        OmniConversationRecord c = summary.Conversation;
        Guid[] assignees = new Guid[c.AssigneeMemberIds.Count];
        for (int i = 0; i < assignees.Length; i++)
        {
            assignees[i] = c.AssigneeMemberIds[i];
        }

        return new OmniConversationWire
        {
            ConversationId = c.Id,
            ChannelAccountId = c.ChannelAccountId,
            // v1 inbound conversations originate only from the Zalo connector; the summary carries no kind column yet.
            Channel = WireChannelKind.ZaloPersonal,
            ContactId = c.ContactId,
            ContactDisplayName = summary.ContactDisplayName,
            ContactAvatarObjectId = summary.ContactAvatarObjectId ?? Guid.Empty,
            State = ToWireState(c.State),
            LastSeq = c.LastSeq,
            LastReadSeq = summary.LastReadSeq,
            UnreadCount = summary.UnreadCount,
            LastMessageAtUnixMs = c.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
            LastMessagePreview = summary.LastMessagePreview,
            AssigneeMemberIds = assignees,
            LastInboundAtUnixMs = c.LastInboundAt?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    /// <summary>
    /// Maps a conversation for an organization-wide push. Per-member read state (<c>LastReadSeq</c>, <c>UnreadCount</c>)
    /// is not known for a group event and is always sent as <c>0</c>; clients must merge group pushes without touching
    /// their own read fields, which are authoritative only from <c>SyncOmniConversations</c> and their own mark-read.
    /// </summary>
    public static OmniConversationWire ToGroupEventWire(OmniConversationSummary summary)
    {
        OmniConversationWire wire = ToWire(summary);
        wire.LastReadSeq = 0;
        wire.UnreadCount = 0;
        return wire;
    }

    public static OmniConversationWire[] ToWire(IReadOnlyList<OmniConversationSummary> summaries)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        OmniConversationWire[] result = new OmniConversationWire[summaries.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(summaries[i]);
        }

        return result;
    }
}
