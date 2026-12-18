// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Handlers.Internal;

/// <summary>
/// Domain-to-wire and wire-to-domain mappers for omnichannel packets and pushes. Session material,
/// external account uids, proxy URLs and phone numbers are never copied onto wire types; fields appended
/// by later contracts are left at their defaults.
/// </summary>
internal static class OmnichannelWireMapper
{
    // Largest Unix millisecond value DateTimeOffset can represent (9999-12-31T23:59:59.999Z).
    private const long MaxUnixMs = 253_402_300_799_999L;

    /// <summary>Maps a wire conversation state to itself when it is a known state; unknown values become <c>0</c>.</summary>
    public static ConversationState ToDomainState(ConversationState state)
        => state is ConversationState.Open or ConversationState.Pending or ConversationState.Resolved ? state : 0;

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
            Kind = account.Kind,
            DisplayName = account.DisplayName,
            State = account.State,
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
            Direction = message.Direction,
            SenderMemberId = message.SenderMemberId ?? Guid.Empty,
            ClientMessageId = message.ClientMessageId ?? Guid.Empty,
            Body = message.Body,
            AttachmentObjectId = message.AttachmentObjectId ?? Guid.Empty,
            AttachmentFileName = message.AttachmentFileName,
            AttachmentContentType = message.AttachmentContentType,
            AttachmentSizeBytes = message.AttachmentSizeBytes,
            DeliveryState = message.DeliveryState,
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
            Channel = ChannelKind.ZaloPersonal,
            ContactId = c.ContactId,
            ContactDisplayName = summary.ContactDisplayName,
            ContactAvatarObjectId = summary.ContactAvatarObjectId ?? Guid.Empty,
            State = c.State,
            LastSeq = c.LastSeq,
            LastReadSeq = summary.LastReadSeq,
            UnreadCount = summary.UnreadCount,
            LastMessageAtUnixMs = c.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
            LastMessagePreview = summary.LastMessagePreview,
            AssigneeMemberIds = assignees,
            LastInboundAtUnixMs = c.LastInboundAt?.ToUnixTimeMilliseconds() ?? 0,
            TagIds = tagIds,
            WaitingSinceUnixMs = c.WaitingSince?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    /// <summary>Maps an inbox row, filling the inbox-only <c>HasPhone</c> and <c>LastOutboundAtUnixMs</c> fields.</summary>
    public static ConversationWire ToWire(OmniInboxRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ConversationWire wire = ToWire(row.Summary);
        wire.HasPhone = row.HasPhone;
        wire.LastOutboundAtUnixMs = row.LastOutboundAt?.ToUnixTimeMilliseconds() ?? 0;
        return wire;
    }

    /// <summary>Maps an inbox row for an organization-wide push (per-member read state is sent as zero).</summary>
    public static ConversationWire ToGroupEventWire(OmniInboxRow row)
    {
        ConversationWire wire = ToWire(row);
        wire.LastReadSeq = 0;
        wire.UnreadCount = 0;
        return wire;
    }

    public static ConversationWire[] ToWire(IReadOnlyList<OmniInboxRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ConversationWire[] result = new ConversationWire[rows.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(rows[i]);
        }

        return result;
    }

    /// <summary>Maps a contact profile. The phone is personal data: callers must have checked conversation visibility.</summary>
    public static ContactWire ToWire(OmniContactProfile contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ContactIdentityWire[] identities = new ContactIdentityWire[contact.Identities.Count];
        for (int i = 0; i < identities.Length; i++)
        {
            OmniContactIdentity identity = contact.Identities[i];
            identities[i] = new ContactIdentityWire
            {
                ChannelAccountId = identity.ChannelAccountId,
                Channel = identity.Channel,
                ProviderDisplayName = identity.ProviderDisplayName,
                FirstSeenAtUnixMs = identity.FirstSeenAt.ToUnixTimeMilliseconds(),
            };
        }

        Guid[] conversationIds = new Guid[contact.ConversationIds.Count];
        for (int i = 0; i < conversationIds.Length; i++)
        {
            conversationIds[i] = contact.ConversationIds[i];
        }

        return new ContactWire
        {
            ContactId = contact.Id,
            DisplayName = contact.DisplayName,
            ProviderDisplayName = contact.ProviderDisplayName,
            Phone = contact.Phone,
            AvatarObjectId = contact.AvatarObjectId ?? Guid.Empty,
            Identities = identities,
            ConversationIds = conversationIds,
            UpdatedAtUnixMs = contact.UpdatedAt.ToUnixTimeMilliseconds(),
        };
    }

    /// <summary>Maps the wire query to the validated-by-service domain query (unknown enum values are rejected by the service).</summary>
    public static OmniInboxQuery ToDomain(ConversationQueryWire? wire)
    {
        if (wire is null)
        {
            return new OmniInboxQuery();
        }

        return new OmniInboxQuery
        {
            ChannelAccountIds = wire.ChannelAccountIds ?? [],
            States = wire.States ?? [],
            Assignee = wire.Assignee,
            AssigneeMemberId = wire.AssigneeMemberId,
            TagIds = wire.TagIds ?? [],
            TagMatchAll = wire.TagMatchAll,
            UnreadOnly = wire.UnreadOnly,
            Reply = wire.Reply,
            Phone = wire.Phone,
            From = wire.FromUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(wire.FromUnixMs, MaxUnixMs)) : null,
            To = wire.ToUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(wire.ToUnixMs, MaxUnixMs)) : null,
            Text = wire.Text ?? string.Empty,
            Sort = wire.Sort == 0 ? ConversationSort.LastMessageDesc : wire.Sort,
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
            Mode = settings.Mode,
            OnlinePolicy = settings.OnlinePolicy,
            Visibility = settings.Visibility,
            ShuffleEachCycle = settings.ShuffleEachCycle,
            AutoAssignFirstReplier = settings.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = settings.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = settings.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = settings.EscalationMaxExtraAgents,
            UseWorkingHours = settings.UseWorkingHours,
            UtcOffsetMinutes = settings.UtcOffsetMinutes,
            WorkingDays = days,
            OffHoursPolicy = settings.OffHoursPolicy,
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
            Mode = wire.Mode,
            OnlinePolicy = wire.OnlinePolicy,
            Visibility = wire.Visibility,
            ShuffleEachCycle = wire.ShuffleEachCycle,
            AutoAssignFirstReplier = wire.AutoAssignFirstReplier,
            MaxUnrepliedPerAgent = wire.MaxUnrepliedPerAgent,
            KeepReturningCustomerAgent = wire.KeepReturningCustomerAgent,
            EscalateUnreadAfterMinutes = wire.EscalateUnreadAfterMinutes,
            EscalationMaxExtraAgents = wire.EscalationMaxExtraAgents,
            UseWorkingHours = wire.UseWorkingHours,
            UtcOffsetMinutes = wire.UtcOffsetMinutes,
            WorkingDays = days,
            OffHoursPolicy = wire.OffHoursPolicy,
        };
        return new SetOmniRoutingSettingsCommand(settings, agents, applyNewWeightsNow);
    }

    public static AgentAvailabilityWire ToWire(OmniAgentAvailabilityRow row)
        => new()
        {
            MemberId = row.MemberId,
            Availability = row.Availability,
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
            Scope = reply.Scope,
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

    /// <summary>Maps a quick reply from the wire. The wire owner is ignored: the service forces the caller as owner.</summary>
    public static UpsertOmniQuickReplyCommand ToCommand(QuickReplyWire wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        return new UpsertOmniQuickReplyCommand
        {
            QuickReplyId = wire.QuickReplyId,
            Scope = wire.Scope,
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
