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
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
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
    private readonly IInboxStore _inbox;
    private readonly IConversationStore _conversations;
    private readonly IMemberDirectoryReader _members;
    private readonly IMemberPermissionResolver _permissions;
    private readonly IFollowUpRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<FollowUpService> _logger;

    /// <summary>Initializes a new <see cref="FollowUpService"/>.</summary>
    public FollowUpService(
        IFollowUpStore followUps,
        IInboxStore inbox,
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
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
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

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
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
        ContactProfile? contact = conversation is null
            ? null
            : await this.FindVisibleContactAsync(context, conversation.ContactId, ct).ConfigureAwait(false);
        if (conversation is null || contact is null)
        {
            return new FollowUpResult(OpStatus.NotFound, null);
        }

        if (await this.HandlerPermissionsAsync(context, input.MemberId, ct).ConfigureAwait(false) is not { } permissions)
        {
            return new FollowUpResult(OpStatus.Invalid, null);
        }

        // A group conversation stays as it was asked for, so that the store refuses it.
        if (conversation.Kind == ChannelConversationKind.Direct)
        {
            conversationId = await this.ConversationForAsync(context.OrganizationId, contact, conversationId, input.MemberId, permissions, ct).ConfigureAwait(false);
        }

        FollowUpWrite write = await _followUps.SetAsync(context.OrganizationId, conversationId, input, context.MemberId, now, ct).ConfigureAwait(false);
        if (write.Status == OpStatus.Ok)
        {
            await this.PublishChangedAsync(context.OrganizationId, write).ConfigureAwait(false);
        }

        return new FollowUpResult(write.Status, write.Open);
    }

    /// <inheritdoc />
    public async Task<FollowUpResult> SetForContactAsync(RequestContext context, Guid contactId, FollowUpRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new FollowUpResult(gate, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (contactId == Guid.Empty || !this.TryRead(context, request, now, out FollowUpInput input))
        {
            return new FollowUpResult(OpStatus.Invalid, null);
        }

        // A second round when a merge gave the contact a conversation between the read and the write.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            ContactProfile? contact = await this.FindVisibleContactAsync(context, contactId, ct).ConfigureAwait(false);
            if (contact is null)
            {
                return new FollowUpResult(OpStatus.NotFound, null);
            }

            if (await this.HandlerPermissionsAsync(context, input.MemberId, ct).ConfigureAwait(false) is not { } permissions)
            {
                return new FollowUpResult(OpStatus.Invalid, null);
            }

            FollowUpWrite write;
            if (contact.ConversationIds.Count == 0)
            {
                if (!SeesWithoutConversation(contact, input.MemberId, permissions))
                {
                    return new FollowUpResult(OpStatus.Invalid, null);
                }

                write = await _followUps.SetForContactAsync(context.OrganizationId, contact.Id, input, context.MemberId, now, ct).ConfigureAwait(false);
                if (write.Status == OpStatus.Conflict)
                {
                    continue;
                }
            }
            else
            {
                if (await this.NewestDirectAsync(context.OrganizationId, contact, input.MemberId, permissions, ct).ConfigureAwait(false) is not { } conversationId)
                {
                    return new FollowUpResult(OpStatus.Invalid, null);
                }

                write = await _followUps.SetAsync(context.OrganizationId, conversationId, input, context.MemberId, now, ct).ConfigureAwait(false);
            }

            if (write.Status == OpStatus.Ok)
            {
                await this.PublishChangedAsync(context.OrganizationId, write).ConfigureAwait(false);
            }

            return new FollowUpResult(write.Status, write.Open);
        }

        return new FollowUpResult(OpStatus.Conflict, null);
    }

    /// <inheritdoc />
    public async Task<FollowUpResult> FinishAsync(RequestContext context, Guid followUpId, int version, FollowUpRequest? following, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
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

        if (await this.FindVisibleAsync(context, followUpId, ct).ConfigureAwait(false) is not var (followUp, contact))
        {
            return new FollowUpResult(OpStatus.NotFound, null);
        }

        if (input is { } wanted)
        {
            if (await this.HandlerPermissionsAsync(context, wanted.MemberId, ct).ConfigureAwait(false) is not { } permissions)
            {
                return new FollowUpResult(OpStatus.Invalid, null);
            }

            if (contact.ConversationIds.Count == 0 && !SeesWithoutConversation(contact, wanted.MemberId, permissions))
            {
                return new FollowUpResult(OpStatus.Invalid, null);
            }

            Guid conversationId = await this.ConversationForAsync(context.OrganizationId, contact, followUp.ConversationId, wanted.MemberId, permissions, ct).ConfigureAwait(false);
            input = wanted with { ConversationId = conversationId };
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
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (await this.FindVisibleAsync(context, followUpId, ct).ConfigureAwait(false) is null)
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
        return profile is not null && await OmnichannelAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false) ? profile : null;
    }

    private async Task<(FollowUpRecord FollowUp, ContactProfile Contact)?> FindVisibleAsync(RequestContext context, Guid followUpId, CancellationToken ct)
    {
        FollowUpRecord? followUp = followUpId == Guid.Empty
            ? null
            : await _followUps.GetAsync(context.OrganizationId, followUpId, ct).ConfigureAwait(false);
        if (followUp is null)
        {
            return null;
        }

        ContactProfile? contact = await this.FindVisibleContactAsync(context, followUp.ContactId, ct).ConfigureAwait(false);
        return contact is null ? null : (followUp, contact);
    }

    // The caller passed the gate; anybody else must be an active member who may handle customers. Null when they may not.
    private async Task<EffectivePermissionSet?> HandlerPermissionsAsync(RequestContext context, Guid memberId, CancellationToken ct)
    {
        if (memberId == context.MemberId.Value)
        {
            return context.Permissions;
        }

        MemberRecord? member = await _members.GetMemberAsync(context.OrganizationId, new MemberId(memberId), ct).ConfigureAwait(false);
        if (member is not { Status: MemberStatus.Active })
        {
            return null;
        }

        EffectivePermissionSet permissions = await _permissions.ResolveEffectivePermissionsAsync(member, ct).ConfigureAwait(false);
        return permissions.HasPermission(Permissions.OmnichannelConversationHandle) ? permissions : null;
    }

    // Who a follow-up without a conversation can be for: the one rule of who sees such a contact.
    private static bool SeesWithoutConversation(ContactProfile contact, Guid memberId, EffectivePermissionSet permissions)
        => contact.CreatedByMemberId == memberId || permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    // The newest direct conversation of the contact that the member sees, else its newest direct one; null for a group.
    private async Task<Guid?> NewestDirectAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        Guid memberId,
        EffectivePermissionSet permissions,
        CancellationToken ct)
    {
        IReadOnlyList<ConversationSummary> rows = await _inbox.ListConversationSummariesAsync(organizationId, MemberId.Empty, contact.ConversationIds, ct).ConfigureAwait(false);
        List<ConversationSummary> direct = [.. rows
            .Where(static r => r.Conversation.Kind == ChannelConversationKind.Direct)
            .OrderByDescending(static r => r.Conversation.LastMessageAt ?? DateTimeOffset.MinValue)
            .ThenBy(static r => r.Conversation.Id)];
        if (direct.Count == 0)
        {
            return null;
        }

        if (permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return direct[0].Conversation.Id;
        }

        IReadOnlyList<Guid> visible = await OmnichannelAccess
            .ListVisibleAsync(_inbox, organizationId, new MemberId(memberId), contact.ConversationIds, firstFound: false, ct)
            .ConfigureAwait(false);
        return (direct.FirstOrDefault(r => visible.Contains(r.Conversation.Id)) ?? direct[0]).Conversation.Id;
    }

    // A follow-up fires only for a member who sees its conversation, and a merged contact has several. The preferred one
    // when they see it, else the most recently active direct one of the contact that they see. When they see none it stays
    // the preferred one, and nobody is told.
    private async Task<Guid> ConversationForAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        Guid preferred,
        Guid memberId,
        EffectivePermissionSet permissions,
        CancellationToken ct)
    {
        if (permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return preferred;
        }

        MemberId member = new(memberId);
        if ((await OmnichannelAccess.ListVisibleAsync(_inbox, organizationId, member, [preferred], firstFound: true, ct).ConfigureAwait(false)).Count > 0)
        {
            return preferred;
        }

        IReadOnlyList<Guid> visible = await OmnichannelAccess
            .ListVisibleAsync(_inbox, organizationId, member, contact.ConversationIds, firstFound: false, ct)
            .ConfigureAwait(false);
        IReadOnlyList<ConversationSummary> rows = await _inbox.ListConversationSummariesAsync(organizationId, MemberId.Empty, visible, ct).ConfigureAwait(false);
        ConversationSummary? latest = rows
            .Where(static r => r.Conversation.Kind == ChannelConversationKind.Direct)
            .OrderByDescending(static r => r.Conversation.LastMessageAt ?? DateTimeOffset.MinValue)
            .ThenBy(static r => r.Conversation.Id)
            .FirstOrDefault();
        return latest?.Conversation.Id ?? preferred;
    }

    // Committed: the publish is not cancelled with the request.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; a client that misses it reads GetFollowUps, or the conversation sync while the row is in its newest page.")]
    private async Task PublishChangedAsync(OrganizationId organizationId, FollowUpWrite write)
    {
        try
        {
            ContactProfile? contact = await _inbox.GetContactAsync(organizationId, write.ContactId, CancellationToken.None).ConfigureAwait(false);
            IReadOnlyList<ConversationSummary> rows = contact is null
                ? []
                : await _inbox.ListConversationSummariesAsync(organizationId, MemberId.Empty, contact.ConversationIds, CancellationToken.None).ConfigureAwait(false);
            await _realtime
                .PublishFollowUpChangedAsync(organizationId, write.ContactId, write.Open, rows, contact?.CreatedByMemberId ?? Guid.Empty, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            s_publishFailed(_logger, organizationId.Value, write.ContactId, ex);
        }
    }
}
