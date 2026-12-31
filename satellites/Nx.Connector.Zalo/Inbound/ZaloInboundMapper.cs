// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Media;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>What happened to one delivered provider message.</summary>
internal enum InboundOutcome
{
    Enqueued,
    Duplicate,

    /// <summary>
    /// Nothing is stored: a backfilled non-text history entry (its content is unparsed provider JSON), or a recall or a removal,
    /// which is not a message.
    /// </summary>
    SkippedHistory,
}

/// <summary>
/// Maps <see cref="ZaloMessageEvent"/> to the versioned inbound payload and enqueues it. Replays are expected
/// (the listener replays history) and are absorbed by the unique provider event key, not by memory.
/// </summary>
internal sealed class ZaloInboundMapper
{
    private readonly IInboundEventStore _inboundEvents;
    private readonly ILogger _logger;
    private readonly ZaloRecallMarker _recalls;
    private readonly ZaloMediaRehoster? _media;
    private readonly ZaloAvatarRefresher? _avatars;
    private readonly ZaloContentShapeLog? _shapeLog;
    private readonly ZaloGroupDirectory? _groups;

    /// <param name="inboundEvents">Inbound event inbox store.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="recalls">Marks the messages that a recall event names.</param>
    /// <param name="media">Re-hosts attachments; when <see langword="null"/> attachments keep their type but no object (placeholder).</param>
    /// <param name="avatars">Keeps contact avatars re-hosted; optional.</param>
    /// <param name="shapeLog">Names-only shape log of unclassified content; optional (default off).</param>
    /// <param name="groups">Cached group titles and member counts for group frames; optional (a group frame is then enqueued without them).</param>
    public ZaloInboundMapper(IInboundEventStore inboundEvents, ILogger logger, ZaloRecallMarker recalls, ZaloMediaRehoster? media = null, ZaloAvatarRefresher? avatars = null, ZaloContentShapeLog? shapeLog = null, ZaloGroupDirectory? groups = null)
    {
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(recalls);
        _recalls = recalls;
        _inboundEvents = inboundEvents;
        _logger = logger;
        _media = media;
        _avatars = avatars;
        _shapeLog = shapeLog;
        _groups = groups;
    }

    /// <summary>Gets the idempotency key for a provider message.</summary>
    public static string ProviderEventKey(ZaloMessageEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return "msg:" + message.MsgId;
    }

    /// <summary>
    /// Maps a message to the neutral inbound payload; <see langword="null"/> for skipped history entries, recalls and removals. A group frame keeps the group id in
    /// <c>ThreadId</c> and the sender in <c>SenderId</c>/<c>SenderName</c>; <paramref name="group"/> supplies its title and member count. Never copies <c>RawJson</c>
    /// (only the id of a quoted message is read out of it) and never carries a provider URL: <paramref name="rehosted"/> holds the already re-hosted attachments (empty ids when re-hosting
    /// was skipped or failed).
    /// </summary>
    public static InboundEventPayload? ToPayload(ZaloMessageEvent message, IReadOnlyList<InboundEventAttachment>? rehosted = null, ZaloGroupMeta? group = null)
    {
        ArgumentNullException.ThrowIfNull(message);

        ZaloClassifiedContent classified = ZaloContentClassifier.Classify(message);
        if (classified.Kind is ZaloContentKind.SkippedHistory or ZaloContentKind.Recall or ZaloContentKind.Removal)
        {
            return null;
        }

        IReadOnlyList<InboundEventAttachment> attachments = rehosted ?? PlaceholderAttachments(classified.Attachments);

        _ = long.TryParse(message.TimestampMs, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp);
        bool isGroup = ZaloThreadTypes.IsGroup(message.ThreadType);
        // On any event of a poll but its creation the sender is a voter, who never leaves this process.
        bool voter = classified.Poll is { Created: false };
        return new InboundEventPayload(
            InboundEventPayload.CurrentVersion,
            message.ThreadId ?? string.Empty,
            message.MsgId ?? string.Empty,
            ClientMessageId: message.CliMsgId ?? string.Empty,
            ContactName: isGroup || message.IsSelf ? string.Empty : message.DisplayName ?? string.Empty,
            TimestampMs: timestamp,
            IsSelf: message.IsSelf && !voter,
            Text: classified.Text,
            Placeholder: PlaceholderFor(classified.MsgType),
            Attachments: attachments,
            IsGroup: isGroup,
            GroupName: group?.Name,
            GroupMemberCount: group?.MemberCount ?? 0,
            SenderId: isGroup && !voter ? message.UidFrom ?? string.Empty : string.Empty,
            SenderName: isGroup && !voter ? message.DisplayName ?? string.Empty : string.Empty,
            QuotedMessageId: voter ? string.Empty : ZaloQuote.MessageId(message.RawJson),
            Poll: classified.Poll);
    }

    // What is missing when the message has no text and no stored file; the provider's own type never goes further.
    private static string PlaceholderFor(string msgType) => msgType switch
    {
        "chat.photo" or "chat.gif" => MessagePlaceholders.Picture,
        "chat.video.msg" => MessagePlaceholders.Video,
        "chat.voice" => MessagePlaceholders.Voice,
        "share.file" => MessagePlaceholders.File,
        "chat.sticker" => MessagePlaceholders.Sticker,
        _ => MessagePlaceholders.Unsupported,
    };

    private static List<InboundEventAttachment> PlaceholderAttachments(IReadOnlyList<ZaloAttachment> provided)
    {
        List<InboundEventAttachment> attachments = [];
        foreach (ZaloAttachment attachment in provided)
        {
            attachments.Add(new InboundEventAttachment(attachment.Type ?? string.Empty, attachment.FileName ?? string.Empty));
        }

        return attachments;
    }

    /// <summary>Converts a backfilled history entry into the live event shape so it takes the same dedupe path.</summary>
    public static ZaloMessageEvent FromHistory(ZaloHistoryMessage history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return new ZaloMessageEvent(
            history.MsgId,
            history.CliMsgId,
            history.MsgType,
            history.SenderId,
            string.Empty,
            history.SenderName,
            history.ThreadId,
            ZaloThreadTypes.ForConversation(history.IsGroup),
            history.Timestamp.ToString(CultureInfo.InvariantCulture),
            new ZaloHistoryContent(history.Content ?? string.Empty),
            [],
            history.IsSelf,
            null,
            [],
            false);
    }

    /// <summary>Maps and enqueues one message for the given account.</summary>
    public async Task<InboundOutcome> HandleAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ZaloMessageEvent message,
        CancellationToken ct,
        ZaloSession? session = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        bool isGroup = ZaloThreadTypes.IsGroup(message.ThreadType);

        ZaloClassifiedContent classified = ZaloContentClassifier.Classify(message);
        _shapeLog?.Record(message, classified);
        if (classified.Kind == ZaloContentKind.SkippedHistory)
        {
            return InboundOutcome.SkippedHistory;
        }

        if (classified.Kind is ZaloContentKind.Recall or ZaloContentKind.Removal)
        {
            if (classified.Kind == ZaloContentKind.Recall)
            {
                bool fromHistory = message.Content is ZaloHistoryContent;
                await _recalls.MarkAsync(organizationId, channelAccountId, message.ThreadId, classified.RecalledMsgIds, fromHistory, ct).ConfigureAwait(false);
            }

            return InboundOutcome.SkippedHistory;
        }

        // Media work happens before the event insert, so a replayed message is turned away here instead of being downloaded
        // and stored again. The insert still decides: only two copies arriving at once can leave an orphan object, which is
        // acceptable. A question that fails counts as "not stored": it must not lose a message that the insert could keep.
        string providerEventKey = ProviderEventKey(message);
        if (_media is not null && classified.Attachments is { Count: > 0 }
            && await this.IsStoredAsync(organizationId, channelAccountId, providerEventKey, ct).ConfigureAwait(false))
        {
            return InboundOutcome.Duplicate;
        }

        IReadOnlyList<InboundEventAttachment>? rehosted = null;
        if (_media is not null && classified.Attachments is { Count: > 0 } provided)
        {
            List<InboundEventAttachment> stored = new(provided.Count);
            foreach (ZaloAttachment attachment in provided)
            {
                stored.Add(await _media.RehostAttachmentAsync(organizationId, attachment, ct).ConfigureAwait(false));
            }

            rehosted = stored;
        }

        // The group list is cached per account (never fetched per message); a missing session or directory enqueues without meta.
        ZaloGroupMeta? meta = isGroup && _groups is not null && session is not null
            ? await _groups.GetAsync(channelAccountId, message.ThreadId ?? string.Empty, session, ct).ConfigureAwait(false)
            : null;
        InboundEventPayload payload = ToPayload(message, rehosted, meta)!;

        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        bool created = await _inboundEvents
            .TryEnqueueInboundEventAsync(organizationId, channelAccountId, providerEventKey, json, ct)
            .ConfigureAwait(false);
        if (created)
        {
            // The account's own message counts too: it can start a conversation whose contact has only the thread id for a name.
            if (!isGroup && _avatars is not null && session is not null && !string.IsNullOrEmpty(message.ThreadId))
            {
                _ = _avatars.Enqueue(organizationId, channelAccountId, message.ThreadId, session);
            }

            if (isGroup && _avatars is not null && meta?.AvatarUrl is { Length: > 0 } groupAvatar && !string.IsNullOrEmpty(message.ThreadId))
            {
                _ = _avatars.EnqueueGroup(organizationId, channelAccountId, message.ThreadId, groupAvatar);
            }

            return InboundOutcome.Enqueued;
        }

        return InboundOutcome.Duplicate;
    }

    /// <summary>
    /// The event key of one received friend event: its control id, or else a new id, so never anything that names the person.
    /// Make it once, when the event arrives: every try to store the event uses the same key.
    /// </summary>
    public static string FriendEventKey(ZaloFriendEvent friend)
    {
        ArgumentNullException.ThrowIfNull(friend);
        return "friend:" + (string.IsNullOrEmpty(friend.ControlId) ? Guid.CreateVersion7().ToString("N") : friend.ControlId);
    }

    /// <summary>Maps a friend event to the neutral payload; <see langword="null"/> when it names no person or no known kind.</summary>
    public static InboundEventPayload? ToPayload(ZaloFriendEvent friend)
    {
        ArgumentNullException.ThrowIfNull(friend);
        int kind = friend.Kind switch
        {
            ZaloFriendEventKind.Requested => (int)ChannelFriendEventKind.Requested,
            ZaloFriendEventKind.Withdrawn => (int)ChannelFriendEventKind.Withdrawn,
            ZaloFriendEventKind.Rejected => (int)ChannelFriendEventKind.Rejected,
            ZaloFriendEventKind.Added => (int)ChannelFriendEventKind.Added,
            ZaloFriendEventKind.Removed => (int)ChannelFriendEventKind.Removed,
            _ => 0,
        };
        if (kind == 0 || string.IsNullOrEmpty(friend.UserId))
        {
            return null;
        }

        ChannelFriendActor actor = friend.IsSelf switch
        {
            true => ChannelFriendActor.Account,
            false => ChannelFriendActor.Person,
            null => ChannelFriendActor.Unknown,
        };
        bool request = kind == (int)ChannelFriendEventKind.Requested;
        string greeting = request ? ZaloPollText.Clean(friend.Greeting, ChannelFriendInvitePolicy.MaxGreetingChars) : string.Empty;
        return new InboundEventPayload(
            InboundEventPayload.CurrentVersion,
            friend.UserId,
            string.Empty,
            TimestampMs: friend.TimestampMs is > 0 and long at ? at : 0,
            Text: greeting.Length > 0 ? greeting : null,
            Placeholder: request && greeting.Length == 0 ? MessagePlaceholders.FriendRequest : string.Empty,
            Friend: new InboundEventFriend(kind, (int)actor, friend.ControlId ?? string.Empty));
    }

    /// <summary>Enqueues one friend event under <paramref name="eventKey"/>.</summary>
    public async Task HandleFriendAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ZaloFriendEvent friend,
        string eventKey,
        CancellationToken ct,
        ZaloSession? session = null)
    {
        if (ToPayload(friend) is not { } payload)
        {
            return;
        }

        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        bool created = await _inboundEvents
            .TryEnqueueInboundEventAsync(organizationId, channelAccountId, eventKey, json, ct)
            .ConfigureAwait(false);

        // The event names no name and no picture: the usual profile read gets them for the person who asked.
        if (created && friend is { Kind: ZaloFriendEventKind.Requested, IsSelf: false } && _avatars is not null && session is not null)
        {
            _ = _avatars.Enqueue(organizationId, channelAccountId, friend.UserId, session, stranger: true);
        }
    }

    // Tolerates the failures that the media insert tolerates; a cancellation by the caller gets out.
    private async Task<bool> IsStoredAsync(OrganizationId organizationId, Guid channelAccountId, string providerEventKey, CancellationToken ct)
    {
        try
        {
            return await _inboundEvents.InboundEventExistsAsync(organizationId, channelAccountId, providerEventKey, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            _logger.InboundFailed(ErrorDescription.Of(ex), channelAccountId);
            return false;
        }
    }
}
