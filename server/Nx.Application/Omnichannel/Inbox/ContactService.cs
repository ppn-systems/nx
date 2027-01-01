// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Access;
using Nx.Application.Omnichannel.Deals;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>
/// Contact profile and bulk mark-read. Reads need
/// <c>omnichannel.conversation.read</c>; editing a contact needs <c>omnichannel.conversation.handle</c>; callers without
/// <c>omnichannel.conversation.assign</c> only see what the inbox visibility mode allows. Phone numbers are never logged.
/// </summary>
public sealed class ContactService : IContactService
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

    private readonly IInboxStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly IContactRealtimeNotifier _realtime;
    private readonly IDealRealtimeNotifier _deals;
    private readonly IFollowUpRealtimeNotifier _followUps;
    private readonly TimeProvider _time;
    private readonly ILogger<ContactService> _logger;

    /// <summary>Initializes a new <see cref="ContactService"/>.</summary>
    public ContactService(
        IInboxStore inbox,
        IMemberDirectoryReader members,
        IContactRealtimeNotifier realtime,
        IDealRealtimeNotifier deals,
        IFollowUpRealtimeNotifier followUps,
        TimeProvider time,
        ILogger<ContactService> logger)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _inbox = inbox;
        _members = members;
        _realtime = realtime;
        _deals = deals;
        _followUps = followUps;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ContactResult> GetContactAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ContactResult(gate, null);
        }

        if (contactId == Guid.Empty)
        {
            return new ContactResult(OpStatus.Invalid, null);
        }

        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        if (profile is null || !await OmnichannelAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false))
        {
            return new ContactResult(OpStatus.NotFound, null);
        }

        return new ContactResult(OpStatus.Ok, profile);
    }

    /// <inheritdoc />
    public async Task<PhoneDuplicatesResult> ListPhoneDuplicatesAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        ContactResult open = await this.GetContactAsync(context, contactId, ct).ConfigureAwait(false);
        if (open.Contact is not { } contact)
        {
            return new PhoneDuplicatesResult(open.Status, []);
        }

        bool applyVisibility = !context.Permissions.SeesEveryConversation();
        IReadOnlyList<PhoneDuplicate> duplicates = await _inbox
            .ListPhoneDuplicatesAsync(context.OrganizationId, context.MemberId, applyVisibility, contact.Id, MaxMergeSources, ct)
            .ConfigureAwait(false);
        return new PhoneDuplicatesResult(OpStatus.Ok, duplicates);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateContactAsync(
        RequestContext context,
        Guid contactId,
        string displayName,
        string phone,
        CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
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
        if (existing is null || !await OmnichannelAccess.CanSeeContactAsync(_inbox, context, existing, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        // The id the caller named, not the survivor the read led to: a form of a merged contact must not be saved over it.
        UpdateContactOutcome outcome = await _inbox
            .UpdateContactAsync(context.OrganizationId, contactId, name.Length == 0 ? null : name, normalizedPhone, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (outcome.Contact is not { } updated)
        {
            return outcome.Status;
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
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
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

        // As for reading a contact: one the caller cannot see answers like one that does not exist.
        foreach (Guid contactId in (Guid[])[targetContactId, .. sources])
        {
            ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
            if (profile is null || !await OmnichannelAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false))
            {
                return OpStatus.NotFound;
            }
        }

        MergeContactsOutcome outcome = await _inbox
            .MergeContactsAsync(context.OrganizationId, context.MemberId, targetContactId, sources, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok || outcome.Survivor is not { } survivor)
        {
            return outcome.Status == OpStatus.Ok ? OpStatus.NotFound : outcome.Status;
        }

        s_contactsMerged(_logger, context.OrganizationId.Value, survivor.Id, outcome.MergedContactIds.Count, null);
        await this.PublishMergedAsync(context.OrganizationId, survivor, outcome, ct).ConfigureAwait(false);
        // Every row of the survivor, not only the moved ones: an open deal that moved changes the step they all show.
        await DealPublishing
            .PublishAsync(_inbox, _deals, _logger, context.OrganizationId, survivor.Id, outcome.ChangedDeals ?? [], conversationsChanged: true, ct)
            .ConfigureAwait(false);
        return OpStatus.Ok;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through GetContact and the sync operations.")]
    private async Task PublishMergedAsync(OrganizationId organizationId, ContactProfile survivor, MergeContactsOutcome outcome, CancellationToken ct)
    {
        try
        {
            // A follow-up that moved or was cancelled changes the rows of the survivor's own conversations too.
            IReadOnlyList<ConversationSummary> rows = await _inbox
                .ListConversationSummariesAsync(organizationId, MemberId.Empty, outcome.FollowUpsChanged ? survivor.ConversationIds : outcome.MovedConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishChannelContactChangedAsync(organizationId, survivor, rows, ct).ConfigureAwait(false);
            if (outcome.FollowUpsChanged)
            {
                await _followUps.PublishFollowUpChangedAsync(organizationId, survivor.Id, outcome.OpenFollowUp, rows, survivor.CreatedByMemberId, ct).ConfigureAwait(false);
            }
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
                .ListConversationSummariesAsync(organizationId, MemberId.Empty, profile.ConversationIds, ct)
                .ConfigureAwait(false);
            await _realtime.PublishChannelContactChangedAsync(organizationId, profile, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.PublishFailed(ex, organizationId.Value, profile.Id);
        }
    }
}
