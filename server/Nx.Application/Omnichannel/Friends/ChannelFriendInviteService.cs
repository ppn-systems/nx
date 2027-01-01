// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel.Friends;

/// <summary>
/// Answers received friend requests. The gates run in a fixed order and stop at the first failure; the audit rows and the
/// log lines carry ids and codes only.
/// </summary>
public sealed class ChannelFriendInviteService : IChannelFriendInviteService
{
    private readonly IChannelMessageStore _messages;
    private readonly IChannelAccountStore _accounts;
    private readonly IChannelFriendRequestStore _friends;
    private readonly IChannelFriendInviteStore _invites;
    private readonly IAuditLogWriter _audit;
    private readonly CallerAccessGuard _guard;
    private readonly ChannelFriendAnswerSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ChannelFriendInviteService"/>.</summary>
    public ChannelFriendInviteService(
        IChannelMessageStore messages,
        IChannelAccountStore accounts,
        IChannelFriendRequestStore friends,
        IChannelFriendInviteStore invites,
        IAuditLogWriter audit,
        CallerAccessGuard guard,
        ChannelFriendAnswerSettings settings,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(invites);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _messages = messages;
        _accounts = accounts;
        _friends = friends;
        _invites = invites;
        _audit = audit;
        _guard = guard;
        _settings = settings;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ChannelFriendAnswerResult> AnswerAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        ChannelFriendInviteAnswer answer,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ChannelFriendAnswerResult(gate);
        }

        if (conversationId == Guid.Empty || messageId == Guid.Empty
            || answer is not (ChannelFriendInviteAnswer.Accept or ChannelFriendInviteAnswer.Decline or ChannelFriendInviteAnswer.Close))
        {
            return new ChannelFriendAnswerResult(OpStatus.Invalid);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return new ChannelFriendAnswerResult(OpStatus.NotFound);
        }

        if (conversation.AssigneeMemberIds.Count > 0 && !CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.MayAssign(context))
        {
            return new ChannelFriendAnswerResult(OpStatus.Forbidden);
        }

        ChannelMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null || message.ConversationId != conversationId || message.FriendInvite is not { } card)
        {
            return new ChannelFriendAnswerResult(OpStatus.NotFound);
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return new ChannelFriendAnswerResult(OpStatus.NotFound);
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (answer == ChannelFriendInviteAnswer.Close)
        {
            // No provider call: the account, its limits and the switch of answering do not matter.
            ChannelFriendAnswerReservation closed = await _invites
                .DismissAsync(
                    context.OrganizationId,
                    conversationId,
                    message.Seq,
                    Audit(context, AuditAction.FriendInviteDismissed, account.Id, conversationId, messageId, null, now),
                    now,
                    ct)
                .ConfigureAwait(false);
            return Result(closed);
        }

        if (!ChannelCapabilitiesTable.For(account.Kind).ReceivedFriendRequests || conversation.Kind != ChannelConversationKind.Direct)
        {
            return this.Refuse(context, OpStatus.Invalid, ChannelFriendRequestRefusal.CapabilityUnsupported, card);
        }

        if (!_settings.Enabled)
        {
            return this.Refuse(context, OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff, card);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return this.Refuse(context, OpStatus.Conflict, ChannelFriendRequestRefusal.AccountNotActive, card);
        }

        // An answer the connector never finished is given back before anything is decided.
        _ = await _friends
            .ExpireStaleAsync(context.OrganizationId, account.Id, now, ChannelFriendRequestPolicy.CommandLifetime, ChannelFriendRequestPolicy.ExpiryGrace, ct)
            .ConfigureAwait(false);

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(context.OrganizationId, account.Id, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (streak.LastBlockedAt is { } blocked && now < blocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            return await this.RefuseAuditedAsync(context, account.Id, ChannelFriendRequestRefusal.AccountPaused, card, now, ct).ConfigureAwait(false);
        }

        bool accept = answer == ChannelFriendInviteAnswer.Accept;
        Guid id = Guid.CreateVersion7();
        ChannelFriendAnswerReservation reservation = await _invites
            .ReserveAsync(
                new ChannelFriendRequestRecord
                {
                    OrganizationId = context.OrganizationId,
                    Id = id,
                    ChannelAccountId = account.Id,
                    Kind = accept ? ChannelFriendRequestKind.Accept : ChannelFriendRequestKind.Decline,
                    Status = ChannelFriendRequestStatus.Pending,
                    RequestedByMemberId = context.MemberId,
                    ConversationId = conversationId,
                    Seq = message.Seq,
                    CreatedAt = now,
                    UpdatedAt = now,
                },
                new ConnectorCommandRecord
                {
                    OrganizationId = context.OrganizationId,
                    Id = id,
                    ChannelKind = account.Kind,
                    ChannelAccountId = account.Id,
                    Kind = accept ? ConnectorCommandKind.AcceptFriendRequest : ConnectorCommandKind.DeclineFriendRequest,
                    State = ConnectorCommandState.Pending,
                    RequestedByMemberId = context.MemberId,
                    ResultJson = BuildRequestJson(conversation.ProviderThreadId),
                    ExpiresAt = now + ChannelFriendRequestPolicy.CommandLifetime,
                },
                Audit(
                    context,
                    accept ? AuditAction.FriendInviteAccepted : AuditAction.FriendInviteDeclined,
                    account.Id,
                    conversationId,
                    messageId,
                    id,
                    now),
                ct)
            .ConfigureAwait(false);

        ChannelFriendRequestRefusal limit = reservation.Outcome switch
        {
            ChannelFriendAnswerReservationOutcome.TooSoon => ChannelFriendRequestRefusal.AnswerTooSoon,
            ChannelFriendAnswerReservationOutcome.Waiting => ChannelFriendRequestRefusal.AnswerWaiting,
            ChannelFriendAnswerReservationOutcome.AttemptsUsed => ChannelFriendRequestRefusal.AnswerAttemptsUsed,
            ChannelFriendAnswerReservationOutcome.DailyCapReached => ChannelFriendRequestRefusal.DailyCapReached,
            ChannelFriendAnswerReservationOutcome.Done
                or ChannelFriendAnswerReservationOutcome.NotFound
                or ChannelFriendAnswerReservationOutcome.Conflict or _ => ChannelFriendRequestRefusal.None,
        };
        return limit == ChannelFriendRequestRefusal.None
            ? Result(reservation)
            : await this.RefuseAuditedAsync(context, account.Id, limit, reservation.Invite, now, ct).ConfigureAwait(false);
    }

    private static ChannelFriendAnswerResult Result(ChannelFriendAnswerReservation reservation)
        => new(
            reservation.Outcome switch
            {
                ChannelFriendAnswerReservationOutcome.Done => OpStatus.Ok,
                ChannelFriendAnswerReservationOutcome.Conflict => OpStatus.Conflict,
                ChannelFriendAnswerReservationOutcome.NotFound
                    or ChannelFriendAnswerReservationOutcome.TooSoon
                    or ChannelFriendAnswerReservationOutcome.Waiting
                    or ChannelFriendAnswerReservationOutcome.AttemptsUsed
                    or ChannelFriendAnswerReservationOutcome.DailyCapReached or _ => OpStatus.NotFound,
            },
            ChannelFriendRequestRefusal.None,
            reservation.Invite);

    private static string BuildRequestJson(string providerUserId)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("providerUserId", providerUserId);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static AuditLogEntry Audit(
        RequestContext context,
        AuditAction action,
        Guid channelAccountId,
        Guid conversationId,
        Guid messageId,
        Guid? requestId,
        DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: AuditDetail.FriendInvite(channelAccountId, conversationId, messageId, requestId),
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: channelAccountId);

    private ChannelFriendAnswerResult Refuse(RequestContext context, OpStatus status, ChannelFriendRequestRefusal refusal, ChannelFriendInviteRecord? card)
    {
        _logger.FriendRequestRefused(context.OrganizationId.Value, context.MemberId.Value, (byte)refusal);
        return new ChannelFriendAnswerResult(status, refusal, card);
    }

    // A pause or a limit reserves nothing, so its audit row is appended on its own.
    private async Task<ChannelFriendAnswerResult> RefuseAuditedAsync(
        RequestContext context,
        Guid channelAccountId,
        ChannelFriendRequestRefusal refusal,
        ChannelFriendInviteRecord? card,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await _audit
            .AppendAsync(
                context.OrganizationId,
                AuditLogEntry.Create(
                    context.OrganizationId,
                    context.MemberId,
                    AuditAction.FriendAttemptRefused,
                    now,
                    detailJson: AuditDetail.FriendAttemptRefused(channelAccountId, (int)refusal),
                    targetKind: AuditTargetKind.ChannelAccount,
                    targetId: channelAccountId),
                ct)
            .ConfigureAwait(false);
        return this.Refuse(context, OpStatus.RateLimited, refusal, card);
    }
}
