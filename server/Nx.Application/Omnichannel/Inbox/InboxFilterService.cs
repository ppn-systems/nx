// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>
/// The filtered inbox. Without the assign permission a caller reads only what the visibility mode of each account shows,
/// whatever the filters ask for.
/// </summary>
public sealed class InboxFilterService : IInboxFilterService
{
    private const int MaxPageSize = 50;
    private const long TicksPerPosition = TimeSpan.TicksPerMicrosecond;

    // The position of a conversation without a message: below every instant.
    private const long UndatedPosition = long.MinValue;

    private readonly IInboxFilterStore _inbox;
    private readonly CallerAccessGuard _guard;

    /// <summary>Initializes a new <see cref="InboxFilterService"/>.</summary>
    public InboxFilterService(IInboxFilterStore inbox, CallerAccessGuard guard)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(guard);

        _inbox = inbox;
        _guard = guard;
    }

    /// <inheritdoc />
    public async Task<InboxListResult> ListAsync(RequestContext context, InboxListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new InboxListResult(gate, [], Guid.Empty, 0);
        }

        InboxCursor? after = null;
        if (!Enum.IsDefined(request.Phone)
            || (request.Unassigned && request.AssigneeMemberId != Guid.Empty)
            || !TryReadBound(request.LastMessageFromUnixMs, out DateTimeOffset? from)
            || !TryReadBound(request.LastMessageToUnixMs, out DateTimeOffset? to)
            || from >= to
            || (request.AfterConversationId != Guid.Empty && !TryReadCursor(request, out after)))
        {
            return new InboxListResult(OpStatus.Invalid, [], Guid.Empty, 0);
        }

        InboxFilter filter = new()
        {
            NotAnswered = request.NotAnswered,
            Unread = request.Unread,
            HasPhone = request.Phone == InboxPhoneFilter.Any ? null : request.Phone == InboxPhoneFilter.WithPhone,
            AssigneeMemberId = request.AssigneeMemberId == Guid.Empty ? null : request.AssigneeMemberId,
            Unassigned = request.Unassigned,
            TagIds = request.TagIds,
            ChannelAccountIds = request.ChannelAccountIds,
            LastMessageFrom = from,
            LastMessageTo = to,
            StageId = request.StageId == Guid.Empty ? null : request.StageId,
        };

        int limit = request.Limit <= 0 || request.Limit > MaxPageSize ? MaxPageSize : request.Limit;
        InboxPage page = await _inbox
            .ListAsync(context.OrganizationId, context.MemberId, !context.Permissions.SeesEveryConversation(), filter, after, limit, ct)
            .ConfigureAwait(false);

        return page.Next is { } next
            ? new InboxListResult(OpStatus.Ok, page.Conversations, next.ConversationId, PositionOf(next.At))
            : new InboxListResult(OpStatus.Ok, page.Conversations, Guid.Empty, 0);
    }

    /// <inheritdoc />
    public async Task<InboxCountsResult> CountAsync(RequestContext context, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);

        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new InboxCountsResult(gate, null);
        }

        InboxCounts counts = await _inbox
            .CountAsync(context.OrganizationId, context.MemberId, !context.Permissions.SeesEveryConversation(), channelAccountIds, ct)
            .ConfigureAwait(false);
        return new InboxCountsResult(OpStatus.Ok, counts);
    }

    private static long PositionOf(DateTimeOffset? at)
        => at is { } instant ? (instant.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TicksPerPosition : UndatedPosition;

    private static bool TryReadCursor(InboxListRequest request, out InboxCursor? cursor)
    {
        cursor = null;
        if (request.AfterPosition == UndatedPosition)
        {
            // Only the newest-first order has rows without a time.
            cursor = new InboxCursor(null, request.AfterConversationId);
            return !request.NotAnswered;
        }

        if (request.AfterPosition < (DateTimeOffset.MinValue.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TicksPerPosition
            || request.AfterPosition > (DateTimeOffset.MaxValue.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TicksPerPosition)
        {
            return false;
        }

        cursor = new InboxCursor(DateTimeOffset.UnixEpoch.AddTicks(request.AfterPosition * TicksPerPosition), request.AfterConversationId);
        return true;
    }

    // 0 means no bound.
    private static bool TryReadBound(long unixMs, out DateTimeOffset? instant)
    {
        instant = null;
        if (unixMs == 0)
        {
            return true;
        }

        if (unixMs < 0 || unixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return false;
        }

        instant = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }
}
