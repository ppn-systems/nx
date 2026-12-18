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
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>
/// Filtered inbox query with unaccented search, contact profile, and bulk mark-read. Reads need
/// <c>omnichannel.conversation.read</c>; editing a contact needs <c>omnichannel.conversation.handle</c>; callers without
/// <c>omnichannel.conversation.assign</c> only see what the inbox visibility mode allows. Search text and phone numbers
/// are never logged.
/// </summary>
public sealed class InboxService : IInboxService
{
    /// <summary>Maximum channel accounts in one query.</summary>
    public const int MaxAccounts = 20;

    /// <summary>Maximum tags in one query.</summary>
    public const int MaxTags = 20;

    /// <summary>Maximum characters of the search text.</summary>
    public const int MaxTextLength = 100;

    /// <summary>Maximum number of conversation states in one query (exactly three valid values; a default the owner may change).</summary>
    public const int MaxStates = 3;

    /// <summary>Maximum conversations in one bulk mark-read.</summary>
    public const int MaxBulkConversations = 100;

    /// <summary>Maximum characters of an agent-edited contact name.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>Default page size when the request carries none.</summary>
    public const int DefaultLimit = 50;

    /// <summary>Largest page size.</summary>
    public const int MaxLimit = 100;

    private readonly IInboxQueryStore _inbox;
    private readonly IConversationStore _conversations;
    private readonly IRoutingSettingsStore _routing;
    private readonly IMemberDirectoryReader _members;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<InboxService> _logger;

    /// <summary>Initializes a new <see cref="InboxService"/>.</summary>
    public InboxService(
        IInboxQueryStore inbox,
        IConversationStore conversations,
        IRoutingSettingsStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<InboxService> logger)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _inbox = inbox;
        _conversations = conversations;
        _routing = routing;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<InboxQueryResult> QueryAsync(
        RequestContext context,
        InboxQuery query,
        long cursorSortKeyUnixMs,
        Guid cursorConversationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        if (!IsValid(query, cursorSortKeyUnixMs, cursorConversationId))
        {
            return Failed(OpStatus.Invalid);
        }

        InboxQuery normalized = query with
        {
            ChannelAccountIds = [.. query.ChannelAccountIds.Distinct()],
            TagIds = [.. query.TagIds.Distinct()],
            Text = query.Text.Trim(),
        };

        int pageSize = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        InboxPage page = await _inbox
            .QueryAsync(
                context.OrganizationId,
                context.MemberId,
                !HasAssign(context),
                normalized,
                cursorSortKeyUnixMs,
                cursorConversationId,
                pageSize,
                ct)
            .ConfigureAwait(false);

        long nextKey = 0;
        Guid nextId = Guid.Empty;
        if (page.Rows.Count > 0)
        {
            ConversationRecord last = page.Rows[^1].Conversation;
            DateTimeOffset? at = normalized.Sort == ConversationSort.WaitingLongest ? last.WaitingSince : last.LastMessageAt;
            nextKey = at?.ToUnixTimeMilliseconds() ?? 0;
            nextId = last.Id;
        }

        return new InboxQueryResult(OpStatus.Ok, page.Rows, page.HasMore, nextKey, nextId);
    }

    /// <inheritdoc />
    public async Task<ContactResult> GetContactAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ContactResult(gate, null);
        }

        if (contactId == Guid.Empty)
        {
            return new ContactResult(OpStatus.Invalid, null);
        }

        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        if (profile is null || !await this.CanSeeContactAsync(context, profile, ct).ConfigureAwait(false))
        {
            return new ContactResult(OpStatus.NotFound, null);
        }

        return new ContactResult(OpStatus.Ok, profile);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateContactAsync(
        RequestContext context,
        Guid contactId,
        string displayName,
        string phone,
        CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        string name = (displayName ?? string.Empty).Trim();
        string rawPhone = (phone ?? string.Empty).Trim();
        if (contactId == Guid.Empty || name.Length > MaxDisplayNameLength)
        {
            return OpStatus.Invalid;
        }

        string? normalizedPhone = null;
        if (rawPhone.Length > 0)
        {
            if (!VietnamesePhoneDetector.TryNormalize(rawPhone, out string parsed))
            {
                return OpStatus.Invalid;
            }

            normalizedPhone = parsed;
        }

        ContactProfile? existing = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        if (existing is null || !await this.CanSeeContactAsync(context, existing, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        ContactProfile? updated = await _inbox
            .UpdateContactAsync(context.OrganizationId, existing.Id, name.Length == 0 ? null : name, normalizedPhone, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (updated is null)
        {
            return OpStatus.NotFound;
        }

        _logger.ContactUpdated(context.OrganizationId.Value, updated.Id);
        await this.PublishContactAsync(context.OrganizationId, updated, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<BulkReadOutcome> BulkMarkReadAsync(
        RequestContext context,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new BulkReadOutcome(gate, 0);
        }

        Guid[] ids = [.. conversationIds.Distinct()];
        if (ids.Length == 0 || ids.Length > MaxBulkConversations || ids.Contains(Guid.Empty))
        {
            return new BulkReadOutcome(OpStatus.Invalid, 0);
        }

        // Invisible or unknown ids are skipped silently so a stale selection never fails the whole request.
        List<Guid> visible = new(ids.Length);
        for (int i = 0; i < ids.Length; i++)
        {
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(context.OrganizationId, ids[i], ct)
                .ConfigureAwait(false);
            if (conversation is not null && await ConversationAccess.CanSeeAsync(_routing, context, conversation, ct).ConfigureAwait(false))
            {
                visible.Add(ids[i]);
            }
        }

        IReadOnlyList<Guid> changed = await _inbox
            .BulkMarkReadAsync(context.OrganizationId, context.MemberId, visible, ct)
            .ConfigureAwait(false);
        _logger.ConversationsMarkedRead(context.OrganizationId.Value, changed.Count);
        return new BulkReadOutcome(OpStatus.Ok, changed.Count);
    }

    private static InboxQueryResult Failed(OpStatus status) => new(status, [], false, 0, Guid.Empty);

    private static bool HasAssign(RequestContext context)
        => context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    private static bool IsValid(InboxQuery query, long cursorSortKeyUnixMs, Guid cursorConversationId)
    {
        if (query.States.Count > MaxStates
            || query.ChannelAccountIds.Count > MaxAccounts
            || query.TagIds.Count > MaxTags
            || query.Text is null
            || query.Text.Length > MaxTextLength
            || cursorSortKeyUnixMs < 0
            || cursorSortKeyUnixMs > Nx.Domain.Common.WireTimestamp.MaxUnixMs
            || (cursorSortKeyUnixMs > 0 && cursorConversationId == Guid.Empty)
            || (query.From is { } from && query.To is { } to && from > to)
            || query.Assignee is < AssigneeFilter.Any or > AssigneeFilter.Member
            || (query.Assignee == AssigneeFilter.Member && query.AssigneeMemberId == Guid.Empty)
            || query.Reply is < ReplyFilter.Any or > ReplyFilter.ReadNotReplied
            || query.Phone is < PhoneFilter.Any or > PhoneFilter.NoPhone
            || query.Sort is not (ConversationSort.LastMessageDesc or ConversationSort.WaitingLongest))
        {
            return false;
        }

        for (int i = 0; i < query.States.Count; i++)
        {
            if (query.States[i] is not (ConversationState.Open or ConversationState.Pending or ConversationState.Resolved))
            {
                return false;
            }
        }

        return true;
    }

    // Assigners see every contact; others need visibility of at least one of the contact's conversations.
    private async Task<bool> CanSeeContactAsync(RequestContext context, ContactProfile profile, CancellationToken ct)
    {
        if (HasAssign(context))
        {
            return true;
        }

        for (int i = 0; i < profile.ConversationIds.Count; i++)
        {
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(context.OrganizationId, profile.ConversationIds[i], ct)
                .ConfigureAwait(false);
            if (conversation is not null && await ConversationAccess.CanSeeAsync(_routing, context, conversation, ct).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through GetContact and the sync operations.")]
    private async Task PublishContactAsync(OrganizationId organizationId, ContactProfile profile, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ConversationSummary> rows = await _inbox
                .GetRowsAsync(organizationId, MemberId.Empty, profile.ConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishChannelContactChangedAsync(organizationId, profile, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.PublishFailed(ex, organizationId.Value, profile.Id);
        }
    }
}
