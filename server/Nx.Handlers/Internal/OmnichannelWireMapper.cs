// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Contacts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Tags;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;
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
    public static SendChannelMessageCommand ToSendChannelMessageCommand(Nx.Contracts.Omnichannel.Messages.C2S.SendChannelMessage packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        Nx.Contracts.Omnichannel.Messages.ChannelMentionWire[]? wire = packet.Mentions;
        List<ChannelMention> mentions = new(wire?.Length ?? 0);
        if (wire is not null)
        {
            foreach (Nx.Contracts.Omnichannel.Messages.ChannelMentionWire mention in wire)
            {
                if (mention is not null)
                {
                    mentions.Add(new ChannelMention(mention.ProviderUserId ?? string.Empty, mention.Offset, mention.Length));
                }
            }
        }

        return new SendChannelMessageCommand(packet.ConversationId, packet.ClientMessageId, packet.Body, packet.AttachmentObjectId, packet.QuotedMessageId, mentions);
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
            ManagerMemberId = account.ManagerMemberId?.Value ?? Guid.Empty,
            EgressProxyId = account.EgressProxyId ?? Guid.Empty,
            DownSinceUnixMs = (account.UnservedSince ?? account.DownSince)?.ToUnixTimeMilliseconds() ?? 0,
            IsUnserved = account.UnservedSince is not null,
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

    public static EgressProxyWire[] ToWire(IReadOnlyList<EgressProxyUsage> proxies)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        EgressProxyWire[] result = new EgressProxyWire[proxies.Count];
        for (int i = 0; i < result.Length; i++)
        {
            EgressProxyRecord proxy = proxies[i].Proxy;
            result[i] = new EgressProxyWire
            {
                ProxyId = proxy.Id,
                Name = proxy.Name,
                Kind = proxy.Kind,
                Host = proxy.Host,
                Port = proxy.Port,
                HasCredentials = proxy.EncryptedCredentials is not null,
                LastCheckedAtUnixMs = proxy.CheckedAt?.ToUnixTimeMilliseconds() ?? 0,
                LastCheckOutcome = proxy.CheckOutcome,
                AccountCount = proxies[i].AccountCount,
            };
        }

        return result;
    }

    public static ChannelMessageWire ToWire(ChannelMessageRecord message)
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
            QuotedMessageId = message.QuotedMessageId ?? Guid.Empty,
            IsRecalled = message.RecalledAt is not null,
            CustomerReaction = message.CustomerReaction,
            AgentReaction = message.AgentReaction,
            SenderProviderUserId = message.SenderProviderUserId,
            SenderDisplayName = message.SenderDisplayName,
            ModSeq = message.ModSeq,
            FailureReason = message.FailureReason,
            Poll = ToPollWire(message.RecalledAt is null ? message.Poll : null),
            FriendInvite = ToInviteWire(message.FriendInvite),
            RemovedFile = message.RecalledAt is null ? message.RemovedFile : RemovedFileKind.None,
        };
    }

    // The request that answers the card stays on the server.
    public static ChannelFriendInviteWire ToInviteWire(ChannelFriendInviteRecord? invite)
        => invite is null
            ? new ChannelFriendInviteWire()
            : new ChannelFriendInviteWire
            {
                HasInvite = true,
                State = invite.State,
                Note = invite.Note,
                RequestedAtUnixMs = invite.RequestedAt.ToUnixTimeMilliseconds(),
                ClosedAtUnixMs = invite.ClosedAt?.ToUnixTimeMilliseconds() ?? 0,
            };

    // The provider's poll and option ids stay on the server.
    public static ChannelPollWire ToPollWire(ChannelPollRecord? poll)
    {
        if (poll is null)
        {
            return new ChannelPollWire();
        }

        return new ChannelPollWire
        {
            HasPoll = true,
            Options = [.. poll.OptionTexts],
            Counts = [.. poll.OptionCounts],
            Chosen = [.. poll.OptionChosen],
            OptionsCut = poll.OptionsCut,
            Multiple = poll.IsMultiple,
            Anonymous = poll.IsAnonymous,
            ResultHidden = poll.IsResultHidden,
            IsOwn = poll.IsOwn,
            IsClosed = poll.IsClosed,
            IsOutdated = poll.IsOutdated,
            ClosesAtUnixMs = poll.ClosesAt?.ToUnixTimeMilliseconds() ?? 0,
            RefreshedAtUnixMs = poll.RefreshedAt?.ToUnixTimeMilliseconds() ?? 0,
            Version = poll.Version,
            CreatedByMemberId = poll.CreatedByMemberId ?? Guid.Empty,
            LastVoteMemberId = poll.LastVoteMemberId ?? Guid.Empty,
            LastVoteAtUnixMs = poll.LastVoteAt?.ToUnixTimeMilliseconds() ?? 0,
        };
    }

    public static ChannelMessageWire[] ToWire(IReadOnlyList<ChannelMessageRecord> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChannelMessageWire[] result = new ChannelMessageWire[messages.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(messages[i]);
        }

        return result;
    }

    public static FollowUpWire ToWire(FollowUpRecord? followUp)
        => followUp is null
            ? new FollowUpWire()
            : new FollowUpWire
            {
                FollowUpId = followUp.Id,
                ContactId = followUp.ContactId,
                ConversationId = followUp.ConversationId,
                Kind = followUp.Kind,
                Note = followUp.Note,
                DueAtUnixMs = followUp.DueAt.ToUnixTimeMilliseconds(),
                MemberId = followUp.MemberId,
                CreatedByMemberId = followUp.CreatedByMemberId,
                CreatedAtUnixMs = followUp.CreatedAt.ToUnixTimeMilliseconds(),
                Version = followUp.Version,
                DoneAtUnixMs = followUp.DoneAt?.ToUnixTimeMilliseconds() ?? 0,
                DoneByMemberId = followUp.DoneByMemberId ?? Guid.Empty,
            };

    public static FollowUpWire[] ToWire(IReadOnlyList<FollowUpRecord> followUps)
    {
        ArgumentNullException.ThrowIfNull(followUps);
        FollowUpWire[] result = new FollowUpWire[followUps.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(followUps[i]);
        }

        return result;
    }

    /// <summary>The summary on the wire, or an empty one for a refusal.</summary>
    public static ConversationWire ToWireOrEmpty(ConversationSummary? summary) => summary is null ? new ConversationWire() : ToWire(summary);

    /// <summary>Maps one conversation summary.</summary>
    public static ConversationWire ToWire(ConversationSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ConversationRecord c = summary.Conversation;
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

        DateTimeOffset? replyDeadline = ReplyWindowPolicy.Deadline(ChannelCapabilitiesTable.For(summary.ChannelKind), c.LastInboundAt);

        return new ConversationWire
        {
            ConversationId = c.Id,
            ChannelAccountId = c.ChannelAccountId,
            Channel = summary.ChannelKind,
            ContactId = c.ContactId,
            ContactDisplayName = summary.ContactDisplayName,
            ContactAvatarObjectId = summary.ContactAvatarObjectId ?? Guid.Empty,
            State = c.State,
            LastSeq = c.LastSeq,
            LastModSeq = c.LastModSeq,
            LastReadSeq = summary.LastReadSeq,
            UnreadCount = summary.UnreadCount,
            LastMessageAtUnixMs = c.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
            LastMessagePreview = summary.LastMessagePreview,
            AssigneeMemberIds = assignees,
            OpenDealStageId = summary.OpenDealStageId ?? Guid.Empty,
            TagIds = tagIds,
            Kind = c.Kind,
            GroupMemberCount = c.GroupMemberCount,
            Pinned = summary.Marker.Pinned,
            MutedUntilUnixMs = summary.Marker.MutedUntilUnixMs,
            ManualUnread = summary.Marker.ManualUnread,
            // 0 means "no window" on the wire, so the "never written" deadline (the epoch) travels as 1.
            ReplyDeadlineAtUnixMs = replyDeadline is DateTimeOffset deadline ? Math.Max(1, deadline.ToUnixTimeMilliseconds()) : 0,
            FollowUpDueAtUnixMs = summary.FollowUpDueAt?.ToUnixTimeMilliseconds() ?? 0,
            IsStranger = summary.IsStranger,
        };
    }

    public static ConversationWire[] ToWire(IReadOnlyList<ConversationSummary> rows)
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
    public static ContactWire ToWire(ContactProfile contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        return new ContactWire
        {
            ContactId = contact.Id,
            DisplayName = contact.DisplayName,
            Phone = contact.Phone,
        };
    }

    /// <summary>Maps the contacts with the same phone number; no phone number travels.</summary>
    public static PhoneDuplicateWire[] ToWire(IReadOnlyList<PhoneDuplicate> duplicates)
    {
        ArgumentNullException.ThrowIfNull(duplicates);
        return
        [
            .. duplicates.Select(static duplicate => new PhoneDuplicateWire
            {
                ContactId = duplicate.ContactId,
                DisplayName = duplicate.DisplayName,
                ConversationId = duplicate.ConversationId,
                ChannelAccountId = duplicate.ChannelAccountId,
                ChannelKind = duplicate.ChannelKind,
            }),
        ];
    }

    /// <summary>
    /// Maps a conversation for an organization-wide push. Per-member read state (<c>LastReadSeq</c>, <c>UnreadCount</c>)
    /// is not known for a group event and is always sent as <c>0</c>; clients must merge group pushes without touching
    /// their own read fields, which are authoritative only from <c>SyncConversations</c> and their own mark-read.
    /// </summary>
    public static CustomerWire[] ToWire(IReadOnlyList<CustomerRecord> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerWire
            {
                ContactId = customer.ContactId,
                DisplayName = customer.DisplayName,
                ConversationId = customer.ConversationId,
                ChannelKind = customer.ChannelKind,
                AssigneeMemberIds = [.. customer.AssigneeMemberIds],
                LastMessageAtUnixMs = customer.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                Deal = customer.Deal is null ? new DealWire() : ToWire(customer.Deal),
                FollowUp = ToWire(customer.FollowUp),
            }),
        ];
    }

    public static CustomerBookRowWire[] ToWire(IReadOnlyList<CustomerBookRow> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerBookRowWire
            {
                ContactId = customer.ContactId,
                DisplayName = customer.DisplayName,
                MaskedPhone = customer.MaskedPhone,
                ChannelKinds = [.. customer.ChannelKinds],
                StageId = customer.StageId,
                TagIds = [.. customer.TagIds],
                AssigneeMemberIds = [.. customer.AssigneeMemberIds],
                TimesBought = customer.TimesBought,
                LastPurchaseAtUnixMs = customer.LastPurchaseAt?.ToUnixTimeMilliseconds() ?? 0,
                LastMessageAtUnixMs = customer.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                AddedAtUnixMs = customer.AddedAt.ToUnixTimeMilliseconds(),
                ConversationId = customer.ConversationId,
            }),
        ];
    }

    public static CustomerImportLine[] ToImportLines(CustomerImportLineWire[] lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return
        [
            .. lines.Select(static line => new CustomerImportLine(
                line.Id,
                line.DisplayName,
                line.PhoneNumber,
                ToDetailsInput(line.BirthDay, line.BirthMonth, line.BirthYear, line.Email, line.Gender))),
        ];
    }

    /// <summary>Copies ids that outlive the packet they arrived in.</summary>
    public static Guid[] CopyIds(Guid[]? ids) => [.. ids ?? []];

    public static CustomerImportOutcome[] CopyOutcomes(IReadOnlyList<CustomerImportOutcome>? outcomes) => [.. outcomes ?? []];

    public static CustomerExportRowWire[] ToWire(IReadOnlyList<CustomerExportRow> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerExportRowWire
            {
                ContactId = customer.Row.ContactId,
                DisplayName = customer.Row.DisplayName,
                PhoneNumber = customer.PhoneNumber,
                ChannelKinds = [.. customer.Row.ChannelKinds],
                StageId = customer.Row.StageId,
                TagIds = [.. customer.Row.TagIds],
                AssigneeMemberIds = [.. customer.Row.AssigneeMemberIds],
                TimesBought = customer.Row.TimesBought,
                LastPurchaseAtUnixMs = customer.Row.LastPurchaseAt?.ToUnixTimeMilliseconds() ?? 0,
                LastMessageAtUnixMs = customer.Row.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                AddedAtUnixMs = customer.Row.AddedAt.ToUnixTimeMilliseconds(),
            }),
        ];
    }

    public static CustomerDetailsWire ToWire(CustomerDetails? details)
        => details is null
            ? new CustomerDetailsWire()
            : new CustomerDetailsWire
            {
                Version = details.Version,
                BirthDay = details.BirthDay,
                BirthMonth = details.BirthMonth,
                BirthYear = details.BirthYear,
                Email = details.Email,
                Gender = details.Gender,
            };

    public static CustomerDetailsInput ToDetailsInput(byte day, byte month, short year, string email, MemberGender gender)
        => new(day, month, year, email, gender);

    public static CustomerBookRequest ToRequest(ListCustomerBook packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return new(
            packet.Text,
            packet.StageId,
            packet.TagIds,
            packet.AssigneeMemberId,
            packet.Unassigned,
            packet.Phone,
            packet.ChannelAccountIds,
            packet.Bought,
            packet.AddedFromUnixMs,
            packet.AddedToUnixMs,
            packet.Order,
            packet.Ascending,
            packet.AfterContactId,
            packet.AfterPosition,
            packet.Limit,
            packet.AfterName,
            packet.Page);
    }

    // An export keeps its own place, so no cursor and no page size are read.
    public static CustomerBookRequest ToRequest(ExportCustomers packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return new(
            packet.Text,
            packet.StageId,
            packet.TagIds,
            packet.AssigneeMemberId,
            packet.Unassigned,
            packet.Phone,
            packet.ChannelAccountIds,
            packet.Bought,
            packet.AddedFromUnixMs,
            packet.AddedToUnixMs,
            packet.Order,
            packet.Ascending,
            Guid.Empty,
            0,
            0);
    }

    public static CustomerStageTotalWire[] ToWire(IReadOnlyList<CustomerStageTotal> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return
        [
            .. stages.Select(static stage => new CustomerStageTotalWire
            {
                StageId = stage.StageId,
                OpenDeals = stage.OpenDeals,
                Amount = stage.Amount,
            }),
        ];
    }

    public static DealWire ToWire(DealRecord deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        return new DealWire
        {
            DealId = deal.Id,
            ContactId = deal.ContactId,
            StageId = deal.StageId,
            Need = deal.Need,
            Amount = deal.Amount ?? DealWire.NoAmount,
            Outcome = deal.Outcome,
            LostReason = deal.LostReason,
            OpenedByMemberId = deal.OpenedBy ?? Guid.Empty,
            ChannelAccountId = deal.ChannelAccountId,
            OpenedAtUnixMs = deal.OpenedAt.ToUnixTimeMilliseconds(),
            ChangedAtUnixMs = deal.ChangedAt.ToUnixTimeMilliseconds(),
            ClosedAtUnixMs = deal.ClosedAt?.ToUnixTimeMilliseconds() ?? 0,
            ClosedByMemberId = deal.ClosedBy ?? Guid.Empty,
            Version = deal.Version,
        };
    }

    public static DealWire[] ToWire(IReadOnlyList<DealRecord> deals)
    {
        ArgumentNullException.ThrowIfNull(deals);
        return [.. deals.Select(static deal => ToWire(deal))];
    }

    public static DealStageWire[] ToWire(IReadOnlyList<DealStageRecord> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return
        [
            .. stages.Select(static stage => new DealStageWire
            {
                StageId = stage.Id,
                Name = stage.Name,
                ColorArgb = stage.ColorArgb,
                SortOrder = stage.SortOrder,
                IsArchived = stage.Archived,
                PipelineId = stage.PipelineId,
            }),
        ];
    }

    public static DealPipelineWire[] ToWire(IReadOnlyList<DealPipelineRecord> pipelines)
    {
        ArgumentNullException.ThrowIfNull(pipelines);
        return
        [
            .. pipelines.Select(static pipeline => new DealPipelineWire
            {
                PipelineId = pipeline.Id,
                Name = pipeline.Name,
                SortOrder = pipeline.SortOrder,
                IsArchived = pipeline.Archived,
                OwnerMemberId = pipeline.OwnerMemberId,
                ForEverybody = pipeline.ForEverybody,
                MemberIds = [.. pipeline.MemberIds],
                IsDefault = pipeline.IsDefault,
                CanUse = pipeline.CanUse,
                CanChange = pipeline.CanChange,
                Stages = ToWire(pipeline.Stages),
            }),
        ];
    }

    public static ConversationWire ToGroupEventWire(ConversationSummary summary)
    {
        ConversationWire wire = ToWire(summary);
        wire.LastReadSeq = 0;
        wire.UnreadCount = 0;
        return wire;
    }

    public static RoutingSettingsWire ToWire(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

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
            Agents = pool,
        };
    }

    /// <summary>Maps wire settings to a domain command; a wire weight of <c>0</c> means the default weight <c>1</c>.</summary>
    public static SetRoutingSettingsCommand ToCommand(RoutingSettingsWire? wire, bool applyNewWeightsNow)
    {
        if (wire is null)
        {
            // An empty channel account id fails validation with OpStatus.Invalid.
            return new SetRoutingSettingsCommand(RoutingSettings.CreateDefault(Guid.Empty), [], false);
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
        };
        return new SetRoutingSettingsCommand(settings, agents, applyNewWeightsNow);
    }

    public static AgentAvailabilityWire ToWire(AgentAvailabilityRow row)
        => new()
        {
            MemberId = row.MemberId,
            Availability = row.Availability,
            IsOnline = row.IsOnline,
            Unreplied = row.Unreplied,
        };

    public static AgentAvailabilityWire[] ToWire(IReadOnlyList<AgentAvailabilityRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        AgentAvailabilityWire[] result = new AgentAvailabilityWire[rows.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(rows[i]);
        }

        return result;
    }

    public static TagWire ToWire(TagRecord tag)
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

    public static TagWire[] ToWire(IReadOnlyList<TagRecord> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        TagWire[] result = new TagWire[tags.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(tags[i]);
        }

        return result;
    }

    public static QuickReplyWire ToWire(QuickReplyRecord reply)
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
            Shortcut = reply.Shortcut,
            Title = reply.Title,
            Body = reply.Body,
            AttachmentObjectIds = attachments,
            SendImmediately = reply.SendImmediately,
            SortOrder = reply.SortOrder,
            UpdatedAtUnixMs = reply.UpdatedAt.ToUnixTimeMilliseconds(),
        };
    }

    public static QuickReplyWire[] ToWire(IReadOnlyList<QuickReplyRecord> replies)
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
    public static UpsertQuickReplyTemplateCommand ToCommand(QuickReplyWire wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        return new UpsertQuickReplyTemplateCommand
        {
            QuickReplyId = wire.QuickReplyId,
            Scope = wire.Scope,
            Shortcut = wire.Shortcut ?? string.Empty,
            Title = wire.Title ?? string.Empty,
            Body = wire.Body ?? string.Empty,
            AttachmentObjectIds = wire.AttachmentObjectIds ?? [],
            SendImmediately = wire.SendImmediately,
            SortOrder = wire.SortOrder,
        };
    }
}
