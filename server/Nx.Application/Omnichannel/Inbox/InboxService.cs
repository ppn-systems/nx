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
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>
/// Contact profile and bulk mark-read. Reads need
/// <c>omnichannel.conversation.read</c>; editing a contact needs <c>omnichannel.conversation.handle</c>; callers without
/// <c>omnichannel.conversation.assign</c> only see what the inbox visibility mode allows. Phone numbers are never logged.
/// </summary>
public sealed class InboxService : IInboxService
{
    /// <summary>Maximum conversations in one bulk mark-read.</summary>
    public const int MaxBulkConversations = 100;

    /// <summary>Maximum characters of an agent-edited contact name.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>Maximum contacts folded into a survivor by one merge.</summary>
    public const int MaxMergeSources = 10;

    private static readonly Action<ILogger, Guid, Guid, int, Exception?> s_contactsMerged = LoggerMessage.Define<Guid, Guid, int>(
        LogLevel.Information,
        new EventId(2234, "ContactsMerged"),
        "Omnichannel contacts merged OrganizationId={OrganizationId}, SurvivorId={SurvivorId}, MergedCount={MergedCount}.");

    private readonly IInboxQueryStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<InboxService> _logger;

    /// <summary>Initializes a new <see cref="InboxService"/>.</summary>
    public InboxService(
        IInboxQueryStore inbox,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<InboxService> logger)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _inbox = inbox;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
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
        if (contactId == Guid.Empty || name.Length > MaxDisplayNameLength || rawPhone.Length > IdentityValidationPolicy.MaxPhoneNumberLength)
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
    public async Task<OpStatus> MergeContactsAsync(
        RequestContext context,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (targetContactId == Guid.Empty || sourceContactIds is null || sourceContactIds.Count == 0 || sourceContactIds.Count > MaxMergeSources)
        {
            return OpStatus.Invalid;
        }

        Guid[] sources = [.. sourceContactIds.Distinct()];
        if (sources.Contains(Guid.Empty) || sources.Contains(targetContactId))
        {
            return OpStatus.Invalid;
        }

        MergeContactsOutcome outcome = await _inbox
            .MergeContactsAsync(context.OrganizationId, context.MemberId, targetContactId, sources, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok || outcome.Survivor is not { } survivor)
        {
            return outcome.Status == OpStatus.Ok ? OpStatus.NotFound : outcome.Status;
        }

        s_contactsMerged(_logger, context.OrganizationId.Value, survivor.Id, outcome.MergedContactIds.Count, null);
        await this.PublishMergedAsync(context.OrganizationId, survivor, outcome.MovedConversationIds, ct).ConfigureAwait(false);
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

        // Invisible or unknown ids are skipped silently so a stale selection never fails the whole request. Assigners see
        // everything and rely on the organization-scoped BulkMarkRead statement to ignore unknown ids.
        IReadOnlyList<Guid> visible = HasAssign(context)
            ? ids
            : await _inbox
                .ListVisibleConversationIdsAsync(context.OrganizationId, context.MemberId, applyVisibility: true, ids, ct)
                .ConfigureAwait(false);

        IReadOnlyList<Guid> changed = await _inbox
            .BulkMarkReadAsync(context.OrganizationId, context.MemberId, visible, ct)
            .ConfigureAwait(false);
        _logger.ConversationsMarkedRead(context.OrganizationId.Value, changed.Count);
        return new BulkReadOutcome(OpStatus.Ok, changed.Count);
    }

    private static bool HasAssign(RequestContext context)
        => context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    // Assigners see every contact; others need visibility of at least one of the contact's conversations.
    private async Task<bool> CanSeeContactAsync(RequestContext context, ContactProfile profile, CancellationToken ct)
    {
        if (HasAssign(context))
        {
            return true;
        }

        IReadOnlyList<Guid> all = profile.ConversationIds;
        for (int offset = 0; offset < all.Count; offset += MaxBulkConversations)
        {
            Guid[] chunk = [.. all.Skip(offset).Take(MaxBulkConversations)];
            IReadOnlyList<Guid> visible = await _inbox
                .ListVisibleConversationIdsAsync(context.OrganizationId, context.MemberId, applyVisibility: true, chunk, ct)
                .ConfigureAwait(false);
            if (visible.Count > 0)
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
    private async Task PublishMergedAsync(OrganizationId organizationId, ContactProfile survivor, IReadOnlyList<Guid> movedConversationIds, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ConversationSummary> rows = await _inbox
                .GetRowsAsync(organizationId, MemberId.Empty, movedConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishChannelContactChangedAsync(organizationId, survivor, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.PublishFailed(ex, organizationId.Value, survivor.Id);
        }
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
