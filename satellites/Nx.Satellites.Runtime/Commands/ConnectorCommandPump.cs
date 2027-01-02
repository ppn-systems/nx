// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime.Commands;

/// <summary>
/// Claims the <c>omni_connector_command</c> rows of one channel and runs each of them once. A command claimed under a stop
/// is given back unstarted, a handler that throws ends its command as failed, and <see cref="WhenIdleAsync"/> drains what
/// runs. What a command does is the handler's alone.
/// </summary>
public sealed class ConnectorCommandPump
{
    private const int ClaimLimit = 10;

    private static readonly TimeSpan s_expireGrace = TimeSpan.FromSeconds(60);

    private readonly IConnectorCommandStore _commands;
    private readonly ChannelKind _kind;
    private readonly Func<ConnectorCommandRecord, CancellationToken, Task> _handle;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    /// <summary>Creates a pump.</summary>
    /// <param name="commands">The command store.</param>
    /// <param name="kind">The channel whose commands this process claims.</param>
    /// <param name="handle">
    /// Runs one claimed command and writes its outcome. It lets an <see cref="OperationCanceledException"/> of the stop out
    /// only while the command has done nothing, so that it can be given back.
    /// </param>
    /// <param name="time">The clock of the write limits.</param>
    /// <param name="logger">The connector's logger.</param>
    public ConnectorCommandPump(
        IConnectorCommandStore commands,
        ChannelKind kind,
        Func<ConnectorCommandRecord, CancellationToken, Task> handle,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _commands = commands;
        _kind = kind;
        _handle = handle;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Claims pending commands of one organization and starts handling them (a long command continues in the background).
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
                .ClaimConnectorCommandsAsync(organizationId, _kind, ClaimLimit, s_expireGrace, write)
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
            await _handle(command, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A handler that already asked the provider for something ends the command itself (or leaves it running, to
            // expire): what arrives here did nothing yet.
            await this.ReleaseAsync([command], ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            await this.TryFailAsync(command).ConfigureAwait(false);
        }
        finally
        {
            _ = _running.TryRemove(command.Id, out _);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A lost write leaves the command to expire; it is logged.")]
    private async Task TryFailAsync(ConnectorCommandRecord command)
    {
        try
        {
            await _commands.UpdateConnectorCommandAsync(
                command.OrganizationId,
                command.Id,
                ConnectorCommandState.Failed,
                JsonSerializer.Serialize(
                    ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.InternalError),
                    ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload),
                CancellationToken.None).ConfigureAwait(false);
            _logger.CommandFailed(command.Id, command.Kind, ConnectorCommandState.Failed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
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
}
