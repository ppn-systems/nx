// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>
/// Records pin, mute and manual-unread changes of a conversation as an intent the connector flushes to the provider, and tells
/// the conversation audience. The marker is shared by every staff member of the channel account (one provider account has one
/// pin list), so writing it needs the same rights as assigning: the assign permission, or the appointed account manager.
/// </summary>
public sealed class ConversationMarkerService : IConversationMarkerService
{
    private static readonly Action<ILogger, Guid, byte, byte, Exception?> s_decided = LoggerMessage.Define<Guid, byte, byte>(
        LogLevel.Information,
        new EventId(2250, "ConversationMarkerDecided"),
        "Conversation marker change ConversationId={ConversationId} Kind={Kind} Status={Status}.");

    private static readonly Action<ILogger, Guid, string, Exception?> s_publishFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(2251, "ConversationMarkerPublishFailed"),
        "Conversation marker event for ConversationId={ConversationId} was not published ({ErrorType}); clients converge on the next change.");

    private readonly IConversationMarkerStore _markers;
    private readonly IConversationStore _conversations;
    private readonly IChannelAccountStore _accounts;
    private readonly CallerAccessGuard _guard;
    private readonly IConversationRealtimeNotifier _realtime;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ConversationMarkerService"/>.</summary>
    public ConversationMarkerService(
        IConversationMarkerStore markers,
        IConversationStore conversations,
        IChannelAccountStore accounts,
        CallerAccessGuard guard,
        IConversationRealtimeNotifier realtime,
        ILogger logger,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(markers);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);

        _markers = markers;
        _conversations = conversations;
        _accounts = accounts;
        _guard = guard;
        _realtime = realtime;
        _logger = logger;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetMarkerAsync(RequestContext context, Guid conversationId, ConversationMarkerChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        OpStatus status = await this.DecideAsync(context, conversationId, change, ct).ConfigureAwait(false);
        s_decided(_logger, conversationId, (byte)change.Kind, (byte)status, null);
        return status;
    }

    private async Task<OpStatus> DecideAsync(RequestContext context, Guid conversationId, ConversationMarkerChange change, CancellationToken ct)
    {
        bool mayAssign = CallerAccessGuard.HasAssign(context);
        OpStatus gate = await _guard
            .RequirePermissionAsync(context, mayAssign ? Permissions.OmnichannelConversationAssign : Permissions.OmnichannelConversationRead, ct)
            .ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (mayAssign && this.IsInvalid(conversationId, change))
        {
            return OpStatus.Invalid;
        }

        ConversationRecord? conversation = conversationId == Guid.Empty
            ? null
            : await _conversations.GetConversationAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        ChannelAccountRecord? account = conversation is null
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);

        if (!mayAssign)
        {
            // A non-assigner learns nothing about existence: unknown conversation, unknown account and a different manager all answer Forbidden.
            if (account?.ManagerMemberId is not { } manager || manager != context.MemberId)
            {
                return OpStatus.Forbidden;
            }

            if (this.IsInvalid(conversationId, change))
            {
                return OpStatus.Invalid;
            }
        }

        if (conversation is null || account is null)
        {
            return OpStatus.NotFound;
        }

        if (!ConversationMarkerPolicy.AcceptsConversation(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind)))
        {
            return OpStatus.Invalid;
        }

        if (account.State == ChannelAccountState.Disabled)
        {
            return OpStatus.Conflict;
        }

        ConversationMarkerRecordResult recorded = await _markers
            .RecordMarkerIntentAsync(context.OrganizationId, conversationId, change, context.MemberId, ct)
            .ConfigureAwait(false);
        switch (recorded)
        {
            case ConversationMarkerRecordResult.Recorded:
                break;
            case ConversationMarkerRecordResult.ConversationNotFound:
                return OpStatus.NotFound;
            case ConversationMarkerRecordResult.AccountNotLinked:
                return OpStatus.Conflict;
            default:
                return OpStatus.Fault;
        }

        await this.PublishAsync(context, conversationId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private bool IsInvalid(Guid conversationId, ConversationMarkerChange change)
    {
        if (conversationId == Guid.Empty || !Enum.IsDefined(change.Kind))
        {
            return true;
        }

        return change.Kind == ConversationMarkerKind.Mute
            && change.Enabled
            && (change.MuteUntil is not DateTimeOffset until || !ConversationMarkerPolicy.ValidateMute(until, _time.GetUtcNow()));
    }

    // The change is already committed: a read or push failure is logged by type name and never changes the answer.
    private async Task PublishAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        try
        {
            ConversationMarkerState? state = await _markers.GetMarkerStateAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
            if (state is not null)
            {
                await _realtime.PublishConversationMarkerChangedAsync(context.OrganizationId, conversationId, state, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            s_publishFailed(_logger, conversationId, ex.GetType().Name, null);
        }
    }
}
