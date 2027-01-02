// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Tags;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Handlers.Mapping;

/// <summary>Maps tags, quick replies and follow-ups between the domain and the wire.</summary>
internal static class InboxCatalogWireMapper
{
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
