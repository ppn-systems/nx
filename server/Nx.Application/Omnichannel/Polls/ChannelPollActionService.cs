// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Application.Omnichannel.Polls;

/// <summary>
/// Queues the votes, ends and creates of channel polls. Every one is asked for by an agent who may handle the conversation,
/// is counted against the limits of the account, and writes an audit row with ids only.
/// </summary>
public sealed class ChannelPollActionService : IChannelPollActionService
{
    private readonly IChannelMessageStore _messages;
    private readonly IChannelAccountStore _accounts;
    private readonly IChannelPollActionStore _actions;
    private readonly IAuditLogWriter _audit;
    private readonly CallerAccessGuard _guard;
    private readonly ChannelPollSettings _settings;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ChannelPollActionService"/>.</summary>
    public ChannelPollActionService(
        IChannelMessageStore messages,
        IChannelAccountStore accounts,
        IChannelPollActionStore actions,
        IAuditLogWriter audit,
        CallerAccessGuard guard,
        ChannelPollSettings settings,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);

        _messages = messages;
        _accounts = accounts;
        _actions = actions;
        _audit = audit;
        _guard = guard;
        _settings = settings;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<VoteChannelPollResult> VoteAsync(
        RequestContext context,
        Guid clientRequestId,
        Guid conversationId,
        Guid messageId,
        int version,
        IReadOnlyList<int> positions,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(positions);
        (Caller? caller, OpStatus status) = await this.OpenAsync(context, clientRequestId, conversationId, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new VoteChannelPollResult(status);
        }

        (ChannelMessageRecord? message, status) = await this.FindPollAsync(context, caller, messageId, ct).ConfigureAwait(false);
        if (message?.Poll is not { } poll)
        {
            return new VoteChannelPollResult(status);
        }

        if (version != poll.Version)
        {
            return new VoteChannelPollResult(OpStatus.Stale, poll);
        }

        if (this.HasEnded(poll) || poll.OptionsCut || !TryWish(poll, positions, out long[] wish))
        {
            return new VoteChannelPollResult(OpStatus.Invalid);
        }

        string request = BuildRequest(conversationId, poll.ProviderPollId, message.Seq, poll.OptionIds, poll.OptionChosen, wish);
        status = await this
            .ReserveAsync(context, caller, clientRequestId, ChannelPollActionKind.Vote, message, request, version, ct)
            .ConfigureAwait(false);
        return new VoteChannelPollResult(status, status == OpStatus.Stale ? await this.ReloadAsync(context, messageId, ct).ConfigureAwait(false) : null);
    }

    /// <inheritdoc />
    public async Task<OpStatus> EndAsync(RequestContext context, Guid clientRequestId, Guid conversationId, Guid messageId, CancellationToken ct)
    {
        (Caller? caller, OpStatus status) = await this.OpenAsync(context, clientRequestId, conversationId, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return status;
        }

        (ChannelMessageRecord? message, status) = await this.FindPollAsync(context, caller, messageId, ct).ConfigureAwait(false);
        if (message?.Poll is not { } poll)
        {
            return status;
        }

        // Ended since the member saw it: they are told it changed, not that sending failed.
        if (this.HasEnded(poll))
        {
            return OpStatus.Stale;
        }

        if (!poll.IsOwn)
        {
            return OpStatus.Invalid;
        }

        // A poll made on the phone has no creator in Nx: only somebody who may assign ends it.
        if (poll.CreatedByMemberId != context.MemberId.Value && !CallerAccessGuard.HasAssign(context))
        {
            return OpStatus.Forbidden;
        }

        string request = BuildRequest(conversationId, poll.ProviderPollId, message.Seq, [], [], []);
        return await this
            .ReserveAsync(context, caller, clientRequestId, ChannelPollActionKind.End, message, request, expectedVersion: null, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> CreateAsync(
        RequestContext context,
        Guid clientRequestId,
        Guid conversationId,
        string question,
        IReadOnlyList<string> options,
        bool multiple,
        bool anonymous,
        CancellationToken ct)
    {
        (Caller? caller, OpStatus status) = await this.OpenAsync(context, clientRequestId, conversationId, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return status;
        }

        if (!ChannelPollDraft.TryCreate(question, options, out ChannelPollDraft? draft))
        {
            return OpStatus.Invalid;
        }

        string request = BuildCreateRequest(conversationId, caller.Conversation.ProviderThreadId, draft, multiple, anonymous);
        return await this
            .ReserveAsync(context, caller, clientRequestId, ChannelPollActionKind.Create, message: null, request, expectedVersion: null, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ChannelPollActionResult> GetAsync(RequestContext context, Guid clientRequestId, CancellationToken ct)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ChannelPollActionResult(gate);
        }

        if (clientRequestId == Guid.Empty)
        {
            return new ChannelPollActionResult(OpStatus.Invalid);
        }

        // Keyed by the caller: another member's request is not there.
        ChannelPollActionRecord? row = await _actions
            .GetByClientRequestAsync(context.OrganizationId, context.MemberId, clientRequestId, ct)
            .ConfigureAwait(false);
        if (row is null)
        {
            return new ChannelPollActionResult(OpStatus.NotFound);
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset overdue = now - ChannelPollActionPolicy.CommandLifetime - ChannelPollActionPolicy.ExpiryGrace;
        if (row.Status == ChannelPollActionStatus.Pending && row.CreatedAt <= overdue)
        {
            _ = await _actions.ExpireAsync(context.OrganizationId, row.Id, overdue, now, ct).ConfigureAwait(false);
            row = await _actions.GetAsync(context.OrganizationId, row.Id, ct).ConfigureAwait(false) ?? row;
        }

        return new ChannelPollActionResult(OpStatus.Ok, row.Kind, row.Status);
    }

    // Permission, conversation, who may act on it, and the account: what every act needs. A request that was stored before
    // answers Ok here, whatever happened to the poll since.
    private async Task<(Caller? Caller, OpStatus Status)> OpenAsync(RequestContext context, Guid clientRequestId, Guid conversationId, CancellationToken ct)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return (null, gate);
        }

        if (clientRequestId == Guid.Empty || conversationId == Guid.Empty)
        {
            return (null, OpStatus.Invalid);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return (null, OpStatus.NotFound);
        }

        if (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context))
        {
            return (null, OpStatus.Forbidden);
        }

        if (await _actions.GetByClientRequestAsync(context.OrganizationId, context.MemberId, clientRequestId, ct).ConfigureAwait(false) is not null)
        {
            return (null, OpStatus.Ok);
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return (null, OpStatus.NotFound);
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind), AgentOutboundAction.Poll))
        {
            return (null, OpStatus.Invalid);
        }

        return !_settings.ActionsEnabled || account.State != ChannelAccountState.Active
            ? (null, OpStatus.Unavailable)
            : (new Caller(conversation, account), OpStatus.Ok);
    }

    private async Task<(ChannelMessageRecord? Message, OpStatus Status)> FindPollAsync(RequestContext context, Caller caller, Guid messageId, CancellationToken ct)
    {
        ChannelMessageRecord? message = messageId == Guid.Empty
            ? null
            : await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        return message is null
            || message.ConversationId != caller.Conversation.Id
            || message.Poll is null
            || message.RecalledAt is not null
            || message.Body.Length == 0
            ? (null, OpStatus.NotFound)
            : (message, OpStatus.Ok);
    }

    private async Task<ChannelPollRecord?> ReloadAsync(RequestContext context, Guid messageId, CancellationToken ct)
        => (await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false))?.Poll;

    private bool HasEnded(ChannelPollRecord poll) => poll.IsClosed || (poll.ClosesAt is { } end && end <= _time.GetUtcNow());

    // The option ids of the positions; false for a position that is not there, one twice, or several in a single choice.
    private static bool TryWish(ChannelPollRecord poll, IReadOnlyList<int> positions, out long[] wish)
    {
        wish = new long[positions.Count];
        if (poll.OptionIds.Count == 0 || (!poll.IsMultiple && positions.Count > 1))
        {
            return false;
        }

        HashSet<int> seen = [];
        for (int i = 0; i < positions.Count; i++)
        {
            int position = positions[i];
            if (position < 0 || position >= poll.OptionIds.Count || !seen.Add(position))
            {
                return false;
            }

            wish[i] = poll.OptionIds[position];
        }

        return true;
    }

    private async Task<OpStatus> ReserveAsync(
        RequestContext context,
        Caller caller,
        Guid clientRequestId,
        ChannelPollActionKind kind,
        ChannelMessageRecord? message,
        string request,
        int? expectedVersion,
        CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        Guid id = Guid.CreateVersion7();
        ChannelPollReservation reservation = await _actions.ReserveAsync(
            new ChannelPollActionRecord
            {
                OrganizationId = context.OrganizationId,
                Id = id,
                ChannelAccountId = caller.Account.Id,
                ConversationId = caller.Conversation.Id,
                PollSeq = message?.Seq,
                ClientRequestId = clientRequestId,
                Kind = kind,
                Status = ChannelPollActionStatus.Pending,
                RequestedByMemberId = context.MemberId,
                CreatedAt = now,
            },
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = id,
                ChannelKind = caller.Account.Kind,
                ChannelAccountId = caller.Account.Id,
                Kind = kind switch
                {
                    ChannelPollActionKind.Vote => ConnectorCommandKind.VoteConversationPoll,
                    ChannelPollActionKind.End => ConnectorCommandKind.EndConversationPoll,
                    ChannelPollActionKind.Create or _ => ConnectorCommandKind.CreateConversationPoll,
                },
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = request,
                ExpiresAt = now + ChannelPollActionPolicy.CommandLifetime,
            },
            Audit(context, ActionOf(kind), caller, kind, id, message?.Id, now),
            expectedVersion,
            ct).ConfigureAwait(false);

        switch (reservation.Outcome)
        {
            case ChannelPollReservationOutcome.Reserved:
            case ChannelPollReservationOutcome.Duplicate:
                return OpStatus.Ok;
            case ChannelPollReservationOutcome.Busy:
                return OpStatus.Conflict;
            case ChannelPollReservationOutcome.Stale:
                return OpStatus.Stale;
            case ChannelPollReservationOutcome.Limited:
                await _audit
                    .AppendAsync(
                        context.OrganizationId,
                        Audit(context, AuditAction.ChannelPollActionRefused, caller, kind, id, message?.Id, now, reservation.Refusal),
                        ct)
                    .ConfigureAwait(false);
                return OpStatus.RateLimited;
            case ChannelPollReservationOutcome.NotFound:
            default:
                return OpStatus.NotFound;
        }
    }

    private static AuditAction ActionOf(ChannelPollActionKind kind) => kind switch
    {
        ChannelPollActionKind.Vote => AuditAction.ChannelPollVoted,
        ChannelPollActionKind.End => AuditAction.ChannelPollEnded,
        ChannelPollActionKind.Create or _ => AuditAction.ChannelPollCreated,
    };

    private static AuditLogEntry Audit(
        RequestContext context,
        AuditAction action,
        Caller caller,
        ChannelPollActionKind kind,
        Guid requestId,
        Guid? messageId,
        DateTimeOffset now,
        string? refusal = null)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: AuditDetail.ChannelPollAction((byte)kind, caller.Conversation.Id, requestId, messageId, refusal),
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: caller.Account.Id);

    // The connector reads these as PollActionRequest. Written by hand: no reflection serializer.
    private static string BuildRequest(
        Guid conversationId,
        long providerPollId,
        long seq,
        IReadOnlyList<long> optionIds,
        IReadOnlyList<bool> chosen,
        IReadOnlyList<long> wish)
        => Write(writer =>
        {
            writer.WriteString("conversationId", conversationId);
            writer.WriteNumber("providerPollId", providerPollId);
            writer.WriteNumber("seq", seq);
            writer.WriteStartArray("optionIds");
            foreach (long id in optionIds)
            {
                writer.WriteNumberValue(id);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("chosen");
            foreach (bool mine in chosen)
            {
                writer.WriteBooleanValue(mine);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("wish");
            foreach (long id in wish)
            {
                writer.WriteNumberValue(id);
            }

            writer.WriteEndArray();
        });

    private static string BuildCreateRequest(Guid conversationId, string threadId, ChannelPollDraft draft, bool multiple, bool anonymous)
        => Write(writer =>
        {
            writer.WriteString("conversationId", conversationId);
            writer.WriteString("threadId", threadId);
            writer.WriteString("question", draft.Question);
            writer.WriteStartArray("options");
            foreach (string option in draft.Options)
            {
                writer.WriteStringValue(option);
            }

            writer.WriteEndArray();
            writer.WriteBoolean("multiple", multiple);
            writer.WriteBoolean("anonymous", anonymous);
        });

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private sealed record Caller(ConversationRecord Conversation, ChannelAccountRecord Account);
}
