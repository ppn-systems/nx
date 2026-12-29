// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.FollowUps;

/// <summary>
/// Follow-ups. Reading needs <c>omnichannel.conversation.read</c>, writing <c>omnichannel.conversation.handle</c>, and
/// both need the caller to see the contact as for reading it. Notes are never logged.
/// </summary>
public sealed class FollowUpService : IFollowUpService
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_publishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2237, "FollowUpPublishFailed"),
        "Follow-up publish failed OrganizationId={OrganizationId}, ContactId={ContactId}.");

    private readonly IFollowUpStore _followUps;
    private readonly IInboxQueryStore _inbox;
    private readonly IConversationStore _conversations;
    private readonly IMemberDirectoryReader _members;
    private readonly IMemberPermissionResolver _permissions;
    private readonly IFollowUpRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<FollowUpService> _logger;

    /// <summary>Initializes a new <see cref="FollowUpService"/>.</summary>
    public FollowUpService(
        IFollowUpStore followUps,
        IInboxQueryStore inbox,
        IConversationStore conversations,
        IMemberDirectoryReader members,
        IMemberPermissionResolver permissions,
        IFollowUpRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<FollowUpService> logger)
    {
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _followUps = followUps;
        _inbox = inbox;
        _conversations = conversations;
        _members = members;
        _permissions = permissions;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<FollowUpListResult> GetAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new FollowUpListResult(gate, null, []);
        }

        ContactProfile? contact = await this.FindVisibleContactAsync(context, contactId, ct).ConfigureAwait(false);
        if (contact is null)
        {
            return new FollowUpListResult(OpStatus.NotFound, null, []);
        }

        FollowUpList list = await _followUps.ListAsync(context.OrganizationId, contact.Id, FollowUpRules.FinishedLimit, ct).ConfigureAwait(false);
        return new FollowUpListResult(OpStatus.Ok, list.Open, list.Finished);
    }

    /// <inheritdoc />
    public async Task<FollowUpResult> SetAsync(RequestContext context, Guid conversationId, FollowUpRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new FollowUpResult(gate, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (conversationId == Guid.Empty || !this.TryRead(context, request, now, out FollowUpInput input))
        {
            return new FollowUpResult(OpStatus.Invalid, null);
        }

        ConversationRecord? conversation = await _conversations.GetConversationAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || await this.FindVisibleContactAsync(context, conversation.ContactId, ct).ConfigureAwait(false) is null)
        {
            return new FollowUpResult(OpStatus.NotFound, null);
        }

        if (!await this.MayHandleAsync(context, input.MemberId, ct).ConfigureAwait(false))
        {
            return new FollowUpResult(OpStatus.Invalid, null);
        }

        FollowUpWrite write = await _followUps.SetAsync(context.OrganizationId, conversationId, input, context.MemberId, now, ct).ConfigureAwait(false);
        if (write.Status == OpStatus.Ok)
        {
            await this.PublishChangedAsync(context.OrganizationId, write).ConfigureAwait(false);
        }

        return new FollowUpResult(write.Status, write.Open);
    }

    /// <inheritdoc />
    public async Task<FollowUpResult> FinishAsync(RequestContext context, Guid followUpId, int version, FollowUpRequest? following, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new FollowUpResult(gate, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        FollowUpInput? input = null;
        if (following is not null)
        {
            if (!this.TryRead(context, following, now, out FollowUpInput read))
            {
                return new FollowUpResult(OpStatus.Invalid, null);
            }

            input = read;
        }

        if (!await this.CanSeeAsync(context, followUpId, ct).ConfigureAwait(false))
        {
            return new FollowUpResult(OpStatus.NotFound, null);
        }

        if (input is { } wanted && !await this.MayHandleAsync(context, wanted.MemberId, ct).ConfigureAwait(false))
        {
            return new FollowUpResult(OpStatus.Invalid, null);
        }

        FollowUpWrite write = await _followUps.FinishAsync(context.OrganizationId, followUpId, version, context.MemberId, input, now, ct).ConfigureAwait(false);
        if (write.Status == OpStatus.Ok)
        {
            await this.PublishChangedAsync(context.OrganizationId, write).ConfigureAwait(false);
        }

        return new FollowUpResult(write.Status, write.Open);
    }

    /// <inheritdoc />
    public async Task<OpStatus> CancelAsync(RequestContext context, Guid followUpId, int version, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (!await this.CanSeeAsync(context, followUpId, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        FollowUpWrite write = await _followUps.CancelAsync(context.OrganizationId, followUpId, version, _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (write.Status == OpStatus.Ok)
        {
            await this.PublishChangedAsync(context.OrganizationId, write).ConfigureAwait(false);
        }

        return write.Status;
    }

    private bool TryRead(RequestContext context, FollowUpRequest request, DateTimeOffset now, out FollowUpInput input)
        => FollowUpRules.TryCreate(
            request.Kind,
            request.Note,
            request.DueAtUnixMs,
            request.MemberId == Guid.Empty ? context.MemberId.Value : request.MemberId,
            now,
            out input);

    private async Task<ContactProfile?> FindVisibleContactAsync(RequestContext context, Guid contactId, CancellationToken ct)
    {
        if (contactId == Guid.Empty)
        {
            return null;
        }

        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        return profile is not null && await ContactVisibility.CanSeeAsync(_inbox, context, profile, ct).ConfigureAwait(false) ? profile : null;
    }

    private async Task<bool> CanSeeAsync(RequestContext context, Guid followUpId, CancellationToken ct)
    {
        FollowUpRecord? followUp = followUpId == Guid.Empty
            ? null
            : await _followUps.GetAsync(context.OrganizationId, followUpId, ct).ConfigureAwait(false);
        return followUp is not null && await this.FindVisibleContactAsync(context, followUp.ContactId, ct).ConfigureAwait(false) is not null;
    }

    // The caller passed the gate; anybody else must be an active member who may handle customers.
    private async Task<bool> MayHandleAsync(RequestContext context, Guid memberId, CancellationToken ct)
    {
        if (memberId == context.MemberId.Value)
        {
            return true;
        }

        MemberRecord? member = await _members.GetMemberAsync(context.OrganizationId, new MemberId(memberId), ct).ConfigureAwait(false);
        if (member is not { Status: MemberStatus.Active })
        {
            return false;
        }

        EffectivePermissionSet permissions = await _permissions.ResolveEffectivePermissionsAsync(member, ct).ConfigureAwait(false);
        return permissions.HasPermission(Permissions.OmnichannelConversationHandle);
    }

    // Committed: the publish is not cancelled with the request.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through GetFollowUps and the conversation sync.")]
    private async Task PublishChangedAsync(OrganizationId organizationId, FollowUpWrite write)
    {
        try
        {
            ContactProfile? contact = await _inbox.GetContactAsync(organizationId, write.ContactId, CancellationToken.None).ConfigureAwait(false);
            IReadOnlyList<ConversationSummary> rows = contact is null
                ? []
                : await _inbox.GetRowsAsync(organizationId, MemberId.Empty, contact.ConversationIds, CancellationToken.None).ConfigureAwait(false);
            await _realtime.PublishFollowUpChangedAsync(organizationId, write.ContactId, write.Open, rows, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            s_publishFailed(_logger, organizationId.Value, write.ContactId, ex);
        }
    }
}
