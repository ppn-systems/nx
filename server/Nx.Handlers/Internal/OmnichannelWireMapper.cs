// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Tags;
using WireChannelAccountState = Nx.Contracts.Omnichannel.ChannelAccountState;
using WireChannelKind = Nx.Contracts.Omnichannel.ChannelKind;
using WireDeliveryState = Nx.Contracts.Omnichannel.DeliveryState;
using WireDirection = Nx.Contracts.Omnichannel.MessageDirection;
using WireQrStatus = Nx.Contracts.Omnichannel.ZaloQrLoginStatus;

namespace Nx.Handlers.Internal;

/// <summary>
/// Domain-to-wire and wire-to-domain mappers for omnichannel packets and pushes. Session material,
/// external account uids, proxy URLs and phone numbers are never copied onto wire types; fields appended
/// by later contracts are left at their defaults.
/// </summary>
internal static class OmnichannelWireMapper
{
    public static ConversationState ToDomainState(ConversationState state)
        => state switch
        {
            ConversationState.Open => ConversationState.Open,
            ConversationState.Pending => ConversationState.Pending,
            ConversationState.Resolved => ConversationState.Resolved,
            _ => 0,
        };

    public static ConversationState ToWireState(ConversationState state)
        => state switch
        {
            ConversationState.Pending => ConversationState.Pending,
            ConversationState.Resolved => ConversationState.Resolved,
            ConversationState.Open => ConversationState.Open,
            _ => ConversationState.Open,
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

    public static SendOmniReplyCommand ToSendReplyCommand(Nx.Contracts.Omnichannel.C2S.SendReply packet)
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

    public static ChannelMessageWire ToWire(OmniMessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new ChannelMessageWire
        {
            MessageId = message.Id,
            ConversationId = message.ConversationId,
            Seq = message.Seq,
            Direction = message.Direction switch
            {
                Nx.Domain.Omnichannel.MessageDirection.Outbound => WireDirection.Outbound,
                Nx.Domain.Omnichannel.MessageDirection.InternalNote => WireDirection.InternalNote,
                Nx.Domain.Omnichannel.MessageDirection.Inbound => WireDirection.Inbound,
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
                Nx.Domain.Omnichannel.DeliveryState.Pending => WireDeliveryState.Pending,
                Nx.Domain.Omnichannel.DeliveryState.Sent => WireDeliveryState.Sent,
                Nx.Domain.Omnichannel.DeliveryState.Failed => WireDeliveryState.Failed,
                Nx.Domain.Omnichannel.DeliveryState.None => WireDeliveryState.None,
                _ => WireDeliveryState.None,
            },
            CreatedAtUnixMs = message.CreatedAt.ToUnixTimeMilliseconds(),
        };
    }

    public static ChannelMessageWire[] ToWire(IReadOnlyList<OmniMessageRecord> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChannelMessageWire[] result = new ChannelMessageWire[messages.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(messages[i]);
        }

        return result;
    }

    public static ConversationWire ToWire(OmniConversationSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        OmniConversationRecord c = summary.Conversation;
        Guid[] assignees = new Guid[c.AssigneeMemberIds.Count];
        for (int i = 0; i < assignees.Length; i++)
        {
            assignees[i] = c.AssigneeMemberIds[i];
        }

        Guid[] tagIds = new Guid[summary.TagIds.Count];
        for (int i = 0; i < tagIds.Length; i++)
        {
            tagIds[i] = summary.TagIds[i];
        }

        return new ConversationWire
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
            TagIds = tagIds,
        };
    }

    /// <summary>
    /// Maps a conversation for an organization-wide push. Per-member read state (<c>LastReadSeq</c>, <c>UnreadCount</c>)
    /// is not known for a group event and is always sent as <c>0</c>; clients must merge group pushes without touching
    /// their own read fields, which are authoritative only from <c>SyncConversations</c> and their own mark-read.
    /// </summary>
    public static ConversationWire ToGroupEventWire(OmniConversationSummary summary)
    {
        ConversationWire wire = ToWire(summary);
        wire.LastReadSeq = 0;
        wire.UnreadCount = 0;
        return wire;
    }

    public static ConversationWire[] ToWire(IReadOnlyList<OmniConversationSummary> summaries)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        ConversationWire[] result = new ConversationWire[summaries.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(summaries[i]);
        }

        return result;
    }

    public static RoutingSettingsWire ToWire(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

        WorkingDayWire[] days = new WorkingDayWire[settings.WorkingDays.Count];
        for (int i = 0; i < days.Length; i++)
        {
            WorkingDay day = settings.WorkingDays[i];
            days[i] = new WorkingDayWire { DayOfWeek = day.DayOfWeek, StartMinute = day.StartMinute, EndMinute = day.EndMinute };
        }

        RoutingAgentWire[] pool = new RoutingAgentWire[agents.Count];
        for (int i = 0; i < pool.Length; i++)
        {
            pool[i] = new RoutingAgentWire { MemberId = agents[i].MemberId, Weight = agents[i].Weight, SortOrder = agents[i].SortOrder };
        }

        return new RoutingSettingsWire
        {
            ChannelAccountId = settings.ChannelAccountId,
            Mode = (RoutingMode)(byte)settings.Mode,
            OnlinePolicy = (OnlinePolicy)(byte)settings.OnlinePolicy,
            Visibility = (VisibilityMode)(byte)settings.Visibility,
            ShuffleEachCycle = settings.ShuffleEachCycle,
            AutoAssignFirstReplier = settings.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = settings.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = settings.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = settings.EscalationMaxExtraAgents,
            UseWorkingHours = settings.UseWorkingHours,
            UtcOffsetMinutes = settings.UtcOffsetMinutes,
            WorkingDays = days,
            OffHoursPolicy = (OffHoursPolicy)(byte)settings.OffHoursPolicy,
            Agents = pool,
        };
    }

    /// <summary>Maps wire settings to a domain command; a wire weight of <c>0</c> means the default weight <c>1</c>.</summary>
    public static SetOmniRoutingSettingsCommand ToCommand(RoutingSettingsWire? wire, bool applyNewWeightsNow)
    {
        if (wire is null)
        {
            // An empty channel account id fails validation with OpStatus.Invalid.
            return new SetOmniRoutingSettingsCommand(RoutingSettings.CreateDefault(Guid.Empty), [], false);
        }

        WorkingDayWire[] wireDays = wire.WorkingDays ?? [];
        List<WorkingDay> days = new(wireDays.Length);
        for (int i = 0; i < wireDays.Length; i++)
        {
            days.Add(new WorkingDay(wireDays[i].DayOfWeek, wireDays[i].StartMinute, wireDays[i].EndMinute));
        }

        RoutingAgentWire[] wireAgents = wire.Agents ?? [];
        List<RoutingAgent> agents = new(wireAgents.Length);
        for (int i = 0; i < wireAgents.Length; i++)
        {
            int weight = wireAgents[i].Weight == 0 ? 1 : wireAgents[i].Weight;
            agents.Add(new RoutingAgent(wireAgents[i].MemberId, weight, wireAgents[i].SortOrder));
        }

        RoutingSettings settings = new()
        {
            ChannelAccountId = wire.ChannelAccountId,
            Mode = (RoutingMode)(byte)wire.Mode,
            OnlinePolicy = (OnlinePolicy)(byte)wire.OnlinePolicy,
            Visibility = (VisibilityMode)(byte)wire.Visibility,
            ShuffleEachCycle = wire.ShuffleEachCycle,
            AutoAssignFirstReplier = wire.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = wire.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = wire.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = wire.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = wire.EscalationMaxExtraAgents,
            UseWorkingHours = wire.UseWorkingHours,
            UtcOffsetMinutes = wire.UtcOffsetMinutes,
            WorkingDays = days,
            OffHoursPolicy = (OffHoursPolicy)(byte)wire.OffHoursPolicy,
        };
        return new SetOmniRoutingSettingsCommand(settings, agents, applyNewWeightsNow);
    }

    public static AgentAvailabilityWire ToWire(OmniAgentAvailabilityRow row)
        => new()
        {
            MemberId = row.MemberId,
            Availability = (AgentAvailability)(byte)row.Availability,
            IsOnline = row.IsOnline,
            OpenAssigned = row.OpenAssigned,
            Unreplied = row.Unreplied,
        };

    public static AgentAvailabilityWire[] ToWire(IReadOnlyList<OmniAgentAvailabilityRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        AgentAvailabilityWire[] result = new AgentAvailabilityWire[rows.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(rows[i]);
        }

        return result;
    }

    public static AgentAvailability ToDomain(AgentAvailability availability) => (AgentAvailability)(byte)availability;

    public static TagWire ToWire(OmniTagRecord tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return new TagWire
        {
            TagId = tag.Id,
            Name = tag.Name,
            ColorArgb = tag.ColorArgb,
            SortOrder = tag.SortOrder,
            IsArchived = tag.Archived,
        };
    }

    public static TagWire[] ToWire(IReadOnlyList<OmniTagRecord> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        TagWire[] result = new TagWire[tags.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(tags[i]);
        }

        return result;
    }

    public static QuickReplyTopicWire ToWire(OmniQuickReplyTopicRecord topic)
    {
        ArgumentNullException.ThrowIfNull(topic);
        return new QuickReplyTopicWire
        {
            TopicId = topic.Id,
            Name = topic.Name,
            ColorArgb = topic.ColorArgb,
            SortOrder = topic.SortOrder,
        };
    }

    public static QuickReplyTopicWire[] ToWire(IReadOnlyList<OmniQuickReplyTopicRecord> topics)
    {
        ArgumentNullException.ThrowIfNull(topics);
        QuickReplyTopicWire[] result = new QuickReplyTopicWire[topics.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(topics[i]);
        }

        return result;
    }

    public static QuickReplyWire ToWire(OmniQuickReplyRecord reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        Guid[] attachments = new Guid[reply.AttachmentObjectIds.Count];
        for (int i = 0; i < attachments.Length; i++)
        {
            attachments[i] = reply.AttachmentObjectIds[i];
        }

        return new QuickReplyWire
        {
            QuickReplyId = reply.Id,
            Scope = ToWire(reply.Scope),
            OwnerMemberId = reply.OwnerMemberId ?? Guid.Empty,
            TopicId = reply.TopicId ?? Guid.Empty,
            Shortcut = reply.Shortcut,
            Title = reply.Title,
            Body = reply.Body,
            AttachmentObjectIds = attachments,
            SendImmediately = reply.SendImmediately,
            SortOrder = reply.SortOrder,
            UpdatedAtUnixMs = reply.UpdatedAt.ToUnixTimeMilliseconds(),
        };
    }

    public static QuickReplyWire[] ToWire(IReadOnlyList<OmniQuickReplyRecord> replies)
    {
        ArgumentNullException.ThrowIfNull(replies);
        QuickReplyWire[] result = new QuickReplyWire[replies.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(replies[i]);
        }

        return result;
    }

    public static QuickReplyScope ToWire(OmniQuickReplyScopeKind scope)
        => scope == OmniQuickReplyScopeKind.Personal ? QuickReplyScope.Personal : QuickReplyScope.Organization;

    public static OmniQuickReplyScopeKind ToDomain(QuickReplyScope scope)
        => scope == QuickReplyScope.Personal ? OmniQuickReplyScopeKind.Personal : OmniQuickReplyScopeKind.Organization;

    /// <summary>Maps a quick reply from the wire. The wire owner is ignored: the service forces the caller as owner.</summary>
    public static UpsertOmniQuickReplyCommand ToCommand(QuickReplyWire wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        return new UpsertOmniQuickReplyCommand
        {
            QuickReplyId = wire.QuickReplyId,
            Scope = ToDomain(wire.Scope),
            TopicId = wire.TopicId,
            Shortcut = wire.Shortcut ?? string.Empty,
            Title = wire.Title ?? string.Empty,
            Body = wire.Body ?? string.Empty,
            AttachmentObjectIds = wire.AttachmentObjectIds ?? [],
            SendImmediately = wire.SendImmediately,
            SortOrder = wire.SortOrder,
        };
    }
}
