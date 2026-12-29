// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the filtered inbox calls to <see cref="IInboxClient"/>. What the server answers is only mapped: it is not put
/// into the conversation list of the session or its store.
/// </summary>
internal sealed class InboxSessionService(
    IConversationSocketClient conversations,
    IWorkspaceSessionState state,
    Func<bool> isWithheld,
    Func<IReadOnlyList<Guid>, CancellationToken, Task<IReadOnlyDictionary<Guid, string>>> memberNames,
    Func<Guid, bool> isSendUnavailable,
    LocalizationService loc) : IInboxClient
{
    private const int PageSize = 50;

    /// <inheritdoc />
    public async Task<InboxPage> LoadAsync(InboxFilter filter, InboxKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!this.MayRead)
        {
            return new InboxPage(OpStatus.Forbidden, [], null);
        }

        InboxListQuery query = new()
        {
            NotAnswered = filter.NotAnswered,
            Unread = filter.Unread,
            Phone = filter.Phone,
            AssigneeMemberId = filter.AssigneeMemberId,
            Unassigned = filter.Unassigned,
            TagIds = filter.TagIds,
            LastMessageFromUnixMs = filter.FromUnixMs,
            LastMessageToUnixMs = filter.ToUnixMs,
            Limit = PageSize,
        };
        InboxPageKey? key = after is null ? null : new InboxPageKey(after.ConversationId, after.Position);
        InboxListOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => conversations.ListInboxAsync(query, key, ct),
            static status => new InboxListOutcome(status, [], null),
            ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return new InboxPage(outcome.Status, [], null);
        }

        Guid[] assignees = [.. outcome.Conversations.SelectMany(static c => c.AssigneeMemberIds).Distinct()];
        IReadOnlyDictionary<Guid, string> names = await memberNames(assignees, ct).ConfigureAwait(false);

        // The right may have gone while the names were read.
        if (!this.MayRead)
        {
            return new InboxPage(OpStatus.Forbidden, [], null);
        }

        return new InboxPage(
            OpStatus.Ok,
            [.. outcome.Conversations.Select(c => OmnichannelModelMapper.MapConversation(c, names, loc, isSendUnavailable(c.ChannelAccountId)))],
            outcome.Next is null ? null : new InboxKey(outcome.Next.ConversationId, outcome.Next.Position));
    }

    /// <inheritdoc />
    public async Task<InboxTotals> LoadTotalsAsync(CancellationToken ct = default)
    {
        if (!this.MayRead)
        {
            return new InboxTotals(OpStatus.Forbidden, 0, 0, 0);
        }

        InboxCountsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => conversations.GetInboxCountsAsync([], ct),
            static status => new InboxCountsOutcome(status, 0, 0, 0),
            ct).ConfigureAwait(false);
        return new InboxTotals(outcome.Status, outcome.NotAnswered, outcome.Unread, outcome.Unassigned);
    }

    private bool MayRead => !isWithheld() && state.OmnichannelPermissions.CanRead;
}
