// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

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
    private readonly ZaloFriendCommandHandler? _friend;
    private readonly ZaloHistoryCommandHandler _history;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    public ZaloCommandProcessor(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IMessageStateStore states,
        IZaloClientFactory clients,
        IZaloSessionApi api,
        SessionMaterialProtector protector,
        IZaloRuntimeController runtimes,
        TimeProvider time,
        ILogger logger,
        ZaloHistoryCommandHandler history,
        IZaloSessionProvider? sessions = null,
        IChannelAccountAuditStore? audit = null,
        IChannelFriendRequestStore? friends = null)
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
        _login = new ZaloLoginCommandHandler(accounts, clients, api, protector, runtimes, auditor, _results, time);
        _account = new ZaloAccountCommandHandler(accounts, runtimes, auditor, _results);
        _thread = new ZaloThreadCommandHandler(states, api, sessions, time, _results);
        _history = history;
        _friend = friends is null ? null : new ZaloFriendCommandHandler(friends, commands, api, sessions, time, logger);
        _logger = logger;
    }

    /// <summary>Claims pending commands of one organization and starts handling them (QR polls continue in the background).</summary>
    public async Task ProcessOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
    {
        ConnectorCommandClaim claim = await _commands
            .ClaimConnectorCommandsAsync(organizationId, ChannelKind.ZaloPersonal, ClaimLimit, s_expireGrace, ct)
            .ConfigureAwait(false);
        if (claim.Expired > 0)
        {
            _logger.CommandsExpired(claim.Expired);
        }

        foreach (ConnectorCommandRecord command in claim.Commands)
        {
            Task handling = this.HandleSafelyAsync(command, ct);
            _running[command.Id] = handling;

            // A handler that finished synchronously already ran its own cleanup before the entry existed.
            if (handling.IsCompleted)
            {
                _ = _running.TryRemove(command.Id, out _);
            }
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
            // Shutting down; the command stays running and the expiry sweep in ProcessOrganizationAsync expires it.
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            await _results.TryFinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "internal_error")).ConfigureAwait(false);
        }
        finally
        {
            _ = _running.TryRemove(command.Id, out _);
        }
    }

    private Task HandleAsync(ConnectorCommandRecord command, CancellationToken ct)
        => command.Kind switch
        {
            ConnectorCommandKind.BeginLogin => _login.StartAsync(command, ct),
            ConnectorCommandKind.CancelLogin => _login.CancelAsync(command),
            ConnectorCommandKind.DisconnectAccount => _account.DisconnectAsync(command, ct),
            ConnectorCommandKind.ReconnectAccount => _account.ReconnectAsync(command, ct),
            ConnectorCommandKind.Seen => _thread.SeenAsync(command, ct),
            ConnectorCommandKind.Recall => _thread.RecallAsync(command, ct),
            ConnectorCommandKind.LoadOlderHistory => _history.RunAsync(command, ct),
            ConnectorCommandKind.FindUserByPhone => _friend is null ? this.UnsupportedAsync(command) : _friend.FindAsync(command, ct),
            ConnectorCommandKind.SendFriendRequest => _friend is null ? this.UnsupportedAsync(command) : _friend.SendAsync(command, ct),
            ConnectorCommandKind.UndoFriendRequest => _friend is null ? this.UnsupportedAsync(command) : _friend.UndoAsync(command, ct),
            _ => this.UnsupportedAsync(command),
        };

    private Task UnsupportedAsync(ConnectorCommandRecord command)
        => _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "unsupported_command"));
}
