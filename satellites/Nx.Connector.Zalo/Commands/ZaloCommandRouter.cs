// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Connector.Zalo.Commands.Account;
using Nx.Connector.Zalo.Commands.Messaging;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Hands each claimed <c>omni_connector_command</c> row of Zalo to its handler. Claiming, giving back and draining are the
/// shared <c>ConnectorCommandPump</c>'s.
/// </summary>
internal sealed class ZaloCommandRouter
{
    private readonly ZaloLoginCommandHandler _login;
    private readonly ZaloAccountCommandHandler _account;
    private readonly ZaloThreadCommandHandler _thread;
    private readonly ZaloFriendRequestCommandHandler _friendRequests;
    private readonly ZaloFriendAnswerCommandHandler _friendAnswers;
    private readonly ZaloHistoryCommandHandler _history;
    private readonly ZaloPollReadCommandHandler _polls;
    private readonly ZaloPollActionCommandHandler _pollActions;
    private readonly ZaloProxyCheckCommandHandler _proxyCheck;
    private readonly ZaloCommandResultWriter _results;
    private readonly ZaloAccountControlCommandHandler? _accountControl;
    private readonly ZaloWorkspaceOperationRouter? _workspaceOperations;
    private readonly ZaloRichMessagingCommandHandler? _richMessaging;

    public ZaloCommandRouter(
        ZaloLoginCommandHandler login,
        ZaloAccountCommandHandler account,
        ZaloThreadCommandHandler thread,
        ZaloFriendRequestCommandHandler friendRequests,
        ZaloFriendAnswerCommandHandler friendAnswers,
        ZaloHistoryCommandHandler history,
        ZaloPollReadCommandHandler polls,
        ZaloPollActionCommandHandler pollActions,
        ZaloProxyCheckCommandHandler proxyCheck,
        ZaloCommandResultWriter results,
        ZaloAccountControlCommandHandler? accountControl = null,
        ZaloWorkspaceOperationRouter? workspaceOperations = null,
        ZaloRichMessagingCommandHandler? richMessaging = null)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(friendRequests);
        ArgumentNullException.ThrowIfNull(friendAnswers);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(polls);
        ArgumentNullException.ThrowIfNull(pollActions);
        ArgumentNullException.ThrowIfNull(proxyCheck);
        ArgumentNullException.ThrowIfNull(results);
        _login = login;
        _account = account;
        _thread = thread;
        _friendRequests = friendRequests;
        _friendAnswers = friendAnswers;
        _history = history;
        _polls = polls;
        _pollActions = pollActions;
        _proxyCheck = proxyCheck;
        _results = results;
        _accountControl = accountControl;
        _workspaceOperations = workspaceOperations;
        _richMessaging = richMessaging;
    }

    public Task HandleAsync(ConnectorCommandRecord command, CancellationToken ct)
        => command.Kind switch
        {
            ConnectorCommandKind.BeginLogin => _login.StartAsync(command, ct),
            ConnectorCommandKind.CancelLogin => _login.CancelAsync(command),
            ConnectorCommandKind.DisconnectAccount => _account.DisconnectAsync(command, ct),
            ConnectorCommandKind.ReconnectAccount => _account.ReconnectAsync(command, ct),
            ConnectorCommandKind.Seen => _thread.MarkSeenAsync(command, ct),
            ConnectorCommandKind.Recall => _thread.RecallAsync(command, ct),
            ConnectorCommandKind.CheckProxy => _proxyCheck.RunAsync(command, ct),
            ConnectorCommandKind.LoadOlderHistory => _history.RunAsync(command, ct),
            ConnectorCommandKind.ReadConversationPoll => _polls.RunAsync(command, ct),
            ConnectorCommandKind.CreateConversationPoll or ConnectorCommandKind.VoteConversationPoll or ConnectorCommandKind.EndConversationPoll
                => _pollActions.RunAsync(command, ct),
            ConnectorCommandKind.FindUserByPhone => _friendRequests.FindAsync(command, ct),
            ConnectorCommandKind.SendFriendRequest => _friendRequests.SendAsync(command, ct),
            ConnectorCommandKind.UndoFriendRequest => _friendRequests.UndoAsync(command, ct),
            ConnectorCommandKind.AcceptFriendRequest => _friendAnswers.AcceptAsync(command, ct),
            ConnectorCommandKind.DeclineFriendRequest => _friendAnswers.DeclineAsync(command, ct),
            ConnectorCommandKind.RunAccountOperation when _accountControl is not null => _accountControl.RunAsync(command, ct),
            ConnectorCommandKind.RunWorkspaceOperation when _workspaceOperations is not null => _workspaceOperations.RunAsync(command, ct),
            ConnectorCommandKind.SendTyping when _richMessaging is not null => _richMessaging.SendTypingAsync(command, ct),
            _ => _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.UnsupportedCommand)),
        };
}
