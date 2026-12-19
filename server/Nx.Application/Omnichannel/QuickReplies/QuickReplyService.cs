// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Storage;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Storage;

namespace Nx.Application.Omnichannel.QuickReplies;

/// <summary>
/// Quick replies and topics. Organization scope needs <c>omnichannel.quick_reply.manage</c>; personal scope needs
/// <c>omnichannel.conversation.handle</c> and is always owned by the caller (the wire owner is ignored).
/// Attachments of a new quick reply must be the caller's own committed roomless image uploads; ids already stored on the reply may be resubmitted.
/// <c>SendImmediately</c> is only a client hint: the server never auto-sends a quick reply. Logs carry ids only.
/// </summary>
public sealed class QuickReplyService : IQuickReplyService
{
    /// <summary>Maximum organization-scope quick replies.</summary>
    public const int MaxOrganizationQuickReplies = 500;

    /// <summary>Maximum personal quick replies per member.</summary>
    public const int MaxPersonalQuickReplies = 200;

    /// <summary>Maximum title length.</summary>
    public const int TitleMaxLength = 80;

    /// <summary>Maximum topic name length.</summary>
    public const int TopicNameMaxLength = 40;

    private readonly IQuickReplyStore _quickReplies;
    private readonly IStorageObjectStore _storage;
    private readonly IMemberDirectoryReader _members;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<QuickReplyService> _logger;

    /// <summary>Initializes a new <see cref="QuickReplyService"/>.</summary>
    public QuickReplyService(
        IQuickReplyStore quickReplies,
        IStorageObjectStore storage,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<QuickReplyService> logger)
    {
        ArgumentNullException.ThrowIfNull(quickReplies);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _quickReplies = quickReplies;
        _storage = storage;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<QuickReplyListResult> ListAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new QuickReplyListResult(gate, [], []);
        }

        IReadOnlyList<QuickReplyTopicRecord> topics = await _quickReplies.ListTopicsAsync(context.OrganizationId, ct).ConfigureAwait(false);
        IReadOnlyList<QuickReplyRecord> replies = await _quickReplies
            .ListVisibleAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        return new QuickReplyListResult(OpStatus.Ok, topics, replies);
    }

    /// <inheritdoc />
    public async Task<QuickReplyUpsertOutcome> UpsertAsync(RequestContext context, UpsertQuickReplyTemplateCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!Enum.IsDefined(command.Scope))
        {
            return new QuickReplyUpsertOutcome(OpStatus.Invalid, Guid.Empty);
        }

        string permission = command.Scope == QuickReplyScope.Organization
            ? Permissions.OmnichannelQuickReplyManage
            : Permissions.OmnichannelConversationHandle;
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, permission, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new QuickReplyUpsertOutcome(gate, Guid.Empty);
        }

        Guid id = command.QuickReplyId;
        QuickReplyRecord? existing = null;
        if (id != Guid.Empty)
        {
            existing = await _quickReplies.GetAsync(context.OrganizationId, id, ct).ConfigureAwait(false);
        }

        // Attachment ids already stored on an accessible quick reply are exempt from the own-upload rule (editing a shared template).
        IReadOnlyCollection<Guid> alreadyAttached = existing is not null && IsAccessible(context, existing)
            ? existing.AttachmentObjectIds
            : [];
        OpStatus validation = await this.ValidateAsync(context, command, alreadyAttached, ct).ConfigureAwait(false);
        if (validation != OpStatus.Ok)
        {
            return new QuickReplyUpsertOutcome(validation, Guid.Empty);
        }

        if (id != Guid.Empty)
        {
            if (existing is null || !IsAccessible(context, existing))
            {
                return new QuickReplyUpsertOutcome(OpStatus.NotFound, Guid.Empty);
            }

            if (existing.Scope != command.Scope)
            {
                return new QuickReplyUpsertOutcome(OpStatus.Invalid, Guid.Empty);
            }
        }

        bool personal = command.Scope == QuickReplyScope.Personal;
        QuickReplyRecord record = new()
        {
            Id = id,
            Scope = command.Scope,
            OwnerMemberId = personal ? context.MemberId.Value : null,
            TopicId = command.TopicId == Guid.Empty ? null : command.TopicId,
            Shortcut = QuickReplyTemplateRenderer.FoldShortcut(command.Shortcut),
            Title = command.Title.Trim(),
            Body = command.Body,
            AttachmentObjectIds = [.. command.AttachmentObjectIds],
            SendImmediately = command.SendImmediately,
            SortOrder = command.SortOrder,
        };

        QuickReplyUpsertResult result = await _quickReplies
            .UpsertAsync(
                context.OrganizationId,
                record,
                context.MemberId,
                MaxOrganizationQuickReplies,
                MaxPersonalQuickReplies,
                _time.GetUtcNow(),
                ct)
            .ConfigureAwait(false);
        OpStatus status = result.Status switch
        {
            QuickReplyWriteStatus.Ok => OpStatus.Ok,
            QuickReplyWriteStatus.NotFound => OpStatus.NotFound,
            QuickReplyWriteStatus.Conflict => OpStatus.Conflict,
            QuickReplyWriteStatus.LimitReached => OpStatus.Invalid,
            _ => OpStatus.Fault,
        };
        if (status != OpStatus.Ok || result.QuickReply is null)
        {
            return new QuickReplyUpsertOutcome(status, Guid.Empty);
        }

        await this.PublishAsync(context, command.Scope, ct).ConfigureAwait(false);
        return new QuickReplyUpsertOutcome(OpStatus.Ok, result.QuickReply.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteAsync(RequestContext context, Guid quickReplyId, CancellationToken ct = default)
    {
        bool manage = context.Permissions.HasPermission(Permissions.OmnichannelQuickReplyManage);
        bool handle = context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle);
        OpStatus gate = await ConversationAccess
            .GateAsync(_members, context, manage ? Permissions.OmnichannelQuickReplyManage : Permissions.OmnichannelConversationHandle, ct)
            .ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        QuickReplyRecord? existing = await _quickReplies.GetAsync(context.OrganizationId, quickReplyId, ct).ConfigureAwait(false);
        if (existing is null || !IsAccessible(context, existing))
        {
            return OpStatus.NotFound;
        }

        bool allowed = existing.Scope == QuickReplyScope.Organization ? manage : handle;
        if (!allowed)
        {
            return OpStatus.Forbidden;
        }

        if (!await _quickReplies.DeleteAsync(context.OrganizationId, quickReplyId, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        await this.PublishAsync(context, existing.Scope, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<QuickReplyTopicUpsertOutcome> UpsertTopicAsync(
        RequestContext context,
        Guid topicId,
        string name,
        uint colorArgb,
        int sortOrder,
        CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelQuickReplyManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new QuickReplyTopicUpsertOutcome(gate, Guid.Empty);
        }

        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length is < 1 or > TopicNameMaxLength)
        {
            return new QuickReplyTopicUpsertOutcome(OpStatus.Invalid, Guid.Empty);
        }

        if (topicId != Guid.Empty
            && await _quickReplies.GetTopicAsync(context.OrganizationId, topicId, ct).ConfigureAwait(false) is null)
        {
            return new QuickReplyTopicUpsertOutcome(OpStatus.NotFound, Guid.Empty);
        }

        QuickReplyTopicRecord stored = await _quickReplies
            .UpsertTopicAsync(
                context.OrganizationId,
                new QuickReplyTopicRecord { Id = topicId, Name = trimmed, ColorArgb = colorArgb, SortOrder = sortOrder },
                _time.GetUtcNow(),
                ct)
            .ConfigureAwait(false);
        await this.PublishAsync(context, QuickReplyScope.Organization, ct).ConfigureAwait(false);
        return new QuickReplyTopicUpsertOutcome(OpStatus.Ok, stored.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteTopicAsync(RequestContext context, Guid topicId, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelQuickReplyManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (!await _quickReplies.DeleteTopicAsync(context.OrganizationId, topicId, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        await this.PublishAsync(context, QuickReplyScope.Organization, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private static bool IsAccessible(RequestContext context, QuickReplyRecord reply)
        => reply.Scope == QuickReplyScope.Organization || reply.OwnerMemberId == context.MemberId.Value;

    private async Task<OpStatus> ValidateAsync(
        RequestContext context,
        UpsertQuickReplyTemplateCommand command,
        IReadOnlyCollection<Guid> alreadyAttached,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command.Shortcut);
        ArgumentNullException.ThrowIfNull(command.Title);
        ArgumentNullException.ThrowIfNull(command.Body);
        ArgumentNullException.ThrowIfNull(command.AttachmentObjectIds);

        string title = command.Title.Trim();
        if (!QuickReplyTemplateRenderer.IsValidShortcut(command.Shortcut)
            || title.Length is < 1 or > TitleMaxLength
            || command.Body.Length > QuickReplyTemplateRenderer.BodyMaxLength
            || !QuickReplyTemplateRenderer.TryValidate(command.Body, out _)
            || command.AttachmentObjectIds.Count > QuickReplyTemplateRenderer.MaxAttachments
            || command.AttachmentObjectIds.Distinct().Count() != command.AttachmentObjectIds.Count
            || (command.Body.Trim().Length == 0 && command.AttachmentObjectIds.Count == 0))
        {
            return OpStatus.Invalid;
        }

        for (int i = 0; i < command.AttachmentObjectIds.Count; i++)
        {
            StorageObjectRecord? stored = await _storage
                .GetObjectAsync(context.OrganizationId, new StorageObjectId(command.AttachmentObjectIds[i]), ct)
                .ConfigureAwait(false);
            if (stored is null
                || stored.Purpose == StorageObjectPurpose.OmniMedia
                || stored.Status != StorageObjectStatus.Committed
                || !stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return OpStatus.Invalid;
            }

            // New attachments must be the caller's own roomless chat uploads; ids already on the stored reply are exempt.
            if (!alreadyAttached.Contains(command.AttachmentObjectIds[i])
                && (stored.Purpose != StorageObjectPurpose.ChatAttachment
                    || stored.RoomId is not null
                    || stored.UploaderId != context.MemberId))
            {
                return OpStatus.Invalid;
            }
        }

        if (command.TopicId != Guid.Empty
            && await _quickReplies.GetTopicAsync(context.OrganizationId, command.TopicId, ct).ConfigureAwait(false) is null)
        {
            return OpStatus.Invalid;
        }

        return OpStatus.Ok;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through ListQuickReplies.")]
    private async Task PublishAsync(RequestContext context, QuickReplyScope scope, CancellationToken ct)
    {
        try
        {
            MemberId? owner = scope == QuickReplyScope.Personal ? context.MemberId : null;
            await _realtime.PublishQuickRepliesChangedAsync(context.OrganizationId, scope, owner, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.QuickReplyPublishFailed(ex, context.OrganizationId.Value, context.MemberId.Value);
        }
    }
}
