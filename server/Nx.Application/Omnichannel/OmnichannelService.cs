// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Application.Omnichannel;

/// <summary>
/// Thin omnichannel inbox facade for the handlers. Every operation delegates to the single-responsibility collaborator
/// that owns it; the collaborators are injected and re-check permissions for each operation.
/// </summary>
public sealed class OmnichannelService : IOmnichannelService
{
    private readonly IChannelAccountService _accounts;
    private readonly IChannelAccountManagerService _accountManager;
    private readonly IConversationSyncService _sync;
    private readonly IConversationHistoryService _history;
    private readonly IConversationAssignmentService _workflow;
    private readonly IOutboundMessageService _outbound;
    private readonly IChannelMessageActionService _actions;
    private readonly IAccessTokenAccountService _tokenAccounts;
    private readonly IConversationMarkerService _markers;

    /// <summary>Initializes a new <see cref="OmnichannelService"/> over its injected collaborators.</summary>
    public OmnichannelService(
        IChannelAccountService accounts,
        IChannelAccountManagerService accountManager,
        IConversationSyncService sync,
        IConversationHistoryService history,
        IConversationAssignmentService workflow,
        IOutboundMessageService outbound,
        IChannelMessageActionService actions,
        IAccessTokenAccountService tokenAccounts,
        IConversationMarkerService markers)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(accountManager);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(outbound);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(tokenAccounts);
        ArgumentNullException.ThrowIfNull(markers);

        _accounts = accounts;
        _accountManager = accountManager;
        _sync = sync;
        _history = history;
        _workflow = workflow;
        _outbound = outbound;
        _actions = actions;
        _tokenAccounts = tokenAccounts;
        _markers = markers;
    }

    /// <inheritdoc />
    public Task<StartQrLoginResult> StartQrLoginAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, Guid proxyId, CancellationToken ct = default)
        => _accounts.StartQrLoginAsync(context, kind, channelAccountId, proxyId, ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default)
        => _accounts.CancelQrLoginAsync(context, loginId, ct);

    /// <inheritdoc />
    public Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default)
        => _accounts.ListChannelAccountsAsync(context, ct);

    /// <inheritdoc />
    public Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => _accounts.DisconnectChannelAccountAsync(context, channelAccountId, ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => _accounts.ReconnectChannelAccountAsync(context, channelAccountId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetChannelAccountManagerAsync(RequestContext context, Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default)
        => _accountManager.SetChannelAccountManagerAsync(context, channelAccountId, managerMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> ConnectAccessTokenAccountAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default)
        => _tokenAccounts.ConnectAccessTokenAccountAsync(context, kind, channelAccountId, externalAccountId, displayName, accessToken, ct);

    /// <inheritdoc />
    public Task<SyncConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default)
        => _sync.SyncConversationsAsync(context, limit, ct);

    /// <inheritdoc />
    public Task<GetConversationResult> GetConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
        => _sync.GetConversationAsync(context, conversationId, ct);

    /// <inheritdoc />
    public Task<SyncConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default)
        => _sync.SyncConversationAsync(context, conversationId, afterModSeq, limit, ct);

    /// <inheritdoc />
    public Task<LoadOlderHistoryResult> LoadOlderHistoryAsync(RequestContext context, Guid conversationId, long beforeSeq, int limit, CancellationToken ct)
        => _history.LoadOlderAsync(context, conversationId, beforeSeq, limit, ct);

    /// <inheritdoc />
    public Task<GroupParticipantsResult> GetGroupParticipantsAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
        => _sync.GetGroupParticipantsAsync(context, conversationId, ct);

    /// <inheritdoc />
    public Task<AppendMessageResult> SendChannelMessageAsync(RequestContext context, SendChannelMessageCommand command, CancellationToken ct = default)
        => _outbound.SendChannelMessageAsync(context, command, ct);

    /// <inheritdoc />
    public Task<AppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
        => _outbound.AddInternalNoteAsync(context, conversationId, clientMessageId, body, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
        => _workflow.SetAssigneesAsync(context, conversationId, assigneeMemberIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetConversationMarkerAsync(RequestContext context, Guid conversationId, ConversationMarkerChange change, CancellationToken ct = default)
        => _markers.SetMarkerAsync(context, conversationId, change, ct);

    /// <inheritdoc />
    public Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Reaction reaction,
        CancellationToken ct = default)
        => _actions.ReactMessageAsync(context, conversationId, messageId, reaction, ct);

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default)
        => _actions.RecallMessageAsync(context, conversationId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default)
        => _actions.MarkReadAsync(context, conversationId, upToSeq, ct);
}
