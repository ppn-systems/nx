// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Processes <c>omni_connector_command</c> rows for Zalo: QR login (poll every 2 s, result JSON written on every
/// change), cancel, disconnect, reconnect, plus ephemeral seen and recall. QR images live only in non-terminal results.
/// </summary>
internal sealed class ZaloCommandProcessor
{
    private const int ClaimLimit = 10;

    private static readonly TimeSpan s_expireGrace = TimeSpan.FromSeconds(60);

    private readonly IConnectorCommandStore _commands;
    private readonly ZaloCommandResultWriter _results;
    private readonly ZaloLoginCommandHandler _login;
    private readonly ZaloAccountCommandHandler _account;
    private readonly ZaloThreadCommandHandler _thread;
    private readonly ZaloFriendRequestCommandHandler? _friendRequests;
    private readonly ZaloFriendAnswerCommandHandler? _friendAnswers;
    private readonly ZaloHistoryCommandHandler _history;
    private readonly ZaloPollReadCommandHandler? _poll;
    private readonly ZaloPollActionCommandHandler? _pollActions;
    private readonly ZaloProxyCheckCommandHandler _proxyCheck;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    public ZaloCommandProcessor(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IChannelMessageStateStore states,
        IZaloClientFactory clients,
        IZaloSessionApi api,
        SessionMaterialProtector protector,
        IZaloRuntimeController runtimes,
        TimeProvider time,
        ILogger logger,
        ZaloHistoryCommandHandler history,
        IZaloSessionProvider? sessions = null,
        IChannelAccountAuditStore? audit = null,
        IChannelFriendRequestStore? friends = null,
        TimeSpan? callTimeout = null,
        ZaloProxyFactory? proxies = null,
        IEgressProxyStore? proxyAssignments = null,
        ZaloPollReadCommandHandler? polls = null,
        ZaloPollActionCommandHandler? pollActions = null,
        IChannelFriendInviteStore? invites = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(history);
        _commands = commands;
        _results = new ZaloCommandResultWriter(commands, logger);
        ZaloAccountAuditor auditor = new(audit, time, logger);
        _login = new ZaloLoginCommandHandler(accounts, clients, api, protector, runtimes, auditor, _results, time, logger, callTimeout, proxies, proxyAssignments);
        _account = new ZaloAccountCommandHandler(accounts, runtimes, auditor, _results);
        _thread = new ZaloThreadCommandHandler(states, api, sessions, time, _results, callTimeout);
        _history = history;
        _poll = polls;
        _pollActions = pollActions;
        _proxyCheck = new ZaloProxyCheckCommandHandler(proxies, _results);
        ZaloFriendTurns friendTurns = new();
        _friendRequests = friends is null ? null : new ZaloFriendRequestCommandHandler(friends, api, sessions, friendTurns, _results, time, logger, callTimeout);
        _friendAnswers = friends is null || invites is null ? null : new ZaloFriendAnswerCommandHandler(friends, invites, api, sessions, friendTurns, _results, time, logger, callTimeout);
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Claims pending commands of one organization and starts handling them (QR polls continue in the background).
    /// <paramref name="ct"/> is the stop signal: once it is set no command starts, and what was claimed goes back to pending.
    /// </summary>
    public async Task ProcessOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return;
        }

        // Not cancelled by the stop: a claim cut half-way would leave it unknown which commands are now running.
        ConnectorCommandClaim claim = null!;
        await StopBoundedWrite.RunAsync(
            async write => claim = await _commands
                .ClaimConnectorCommandsAsync(organizationId, ChannelKind.ZaloPersonal, ClaimLimit, s_expireGrace, write)
                .ConfigureAwait(false),
            _time,
            ct).ConfigureAwait(false);
        if (claim.Expired > 0)
        {
            _logger.CommandsExpired(claim.Expired);
        }

        List<ConnectorCommandRecord> unstarted = [];
        foreach (ConnectorCommandRecord command in claim.Commands)
        {
            if (ct.IsCancellationRequested)
            {
                unstarted.Add(command);
                continue;
            }

            Task handling = this.HandleSafelyAsync(command, ct);
            _running[command.Id] = handling;

            // A handler that finished synchronously already ran its own cleanup before the entry existed.
            if (handling.IsCompleted)
            {
                _ = _running.TryRemove(command.Id, out _);
            }
        }

        if (unstarted.Count > 0)
        {
            await this.ReleaseAsync(unstarted, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Waits for every command handler started so far (used on shutdown and in tests).</summary>
    public async Task WhenIdleAsync()
    {
        while (!_running.IsEmpty)
        {
            foreach (KeyValuePair<Guid, Task> running in _running)
            {
                await running.Value.ConfigureAwait(false);
                _ = _running.TryRemove(running.Key, out _);
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: one failing command must not stop the connector; it is logged and the command marked failed.")]
    private async Task HandleSafelyAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        try
        {
            await this.HandleAsync(command, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A handler that already asked Zalo for something ends the command itself (or leaves it running, to expire):
            // what arrives here did nothing yet.
            await this.ReleaseAsync([command], ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            await _results.TryFinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.InternalError)).ConfigureAwait(false);
        }
        finally
        {
            _ = _running.TryRemove(command.Id, out _);
        }
    }

    // One write limit for all of them; a command that cannot be given back stays running and expires.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed release only leaves the command to expire; it is logged.")]
    private async Task ReleaseAsync(List<ConnectorCommandRecord> commands, CancellationToken stop)
    {
        try
        {
            await StopBoundedWrite.RunAsync(
                async write =>
                {
                    foreach (ConnectorCommandRecord command in commands)
                    {
                        await _commands.ReleaseConnectorCommandAsync(command.OrganizationId, command.Id, write).ConfigureAwait(false);
                    }
                },
                _time,
                stop).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), commands[0].Id);
        }
    }

    private Task HandleAsync(ConnectorCommandRecord command, CancellationToken ct)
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
            ConnectorCommandKind.ReadConversationPoll => _poll is null ? this.UnsupportedAsync(command) : _poll.RunAsync(command, ct),
            ConnectorCommandKind.CreateConversationPoll or ConnectorCommandKind.VoteConversationPoll or ConnectorCommandKind.EndConversationPoll
                => _pollActions is null ? this.UnsupportedAsync(command) : _pollActions.RunAsync(command, ct),
            ConnectorCommandKind.FindUserByPhone => _friendRequests is null ? this.UnsupportedAsync(command) : _friendRequests.FindAsync(command, ct),
            ConnectorCommandKind.SendFriendRequest => _friendRequests is null ? this.UnsupportedAsync(command) : _friendRequests.SendAsync(command, ct),
            ConnectorCommandKind.UndoFriendRequest => _friendRequests is null ? this.UnsupportedAsync(command) : _friendRequests.UndoAsync(command, ct),
            ConnectorCommandKind.AcceptFriendRequest => _friendAnswers is null ? this.UnsupportedAsync(command) : _friendAnswers.AcceptAsync(command, ct),
            ConnectorCommandKind.DeclineFriendRequest => _friendAnswers is null ? this.UnsupportedAsync(command) : _friendAnswers.DeclineAsync(command, ct),
            _ => this.UnsupportedAsync(command),
        };

    private Task UnsupportedAsync(ConnectorCommandRecord command)
        => _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.UnsupportedCommand));
}
