// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Internal;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Writes the state and result JSON of a connector command.</summary>
internal sealed class ZaloCommandResultWriter
{
    private readonly IConnectorCommandStore _commands;
    private readonly ILogger _logger;

    public ZaloCommandResultWriter(
        IConnectorCommandStore commands,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(logger);
        _commands = commands;
        _logger = logger;
    }

    public Task WriteAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result, CancellationToken ct)
        => _commands.UpdateConnectorCommandAsync(
            command.OrganizationId,
            command.Id,
            state,
            JsonSerializer.Serialize(result, ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload),
            ct);

    // The friend commands have a result of their own. Their writes are of outcomes already known, which a stop must not lose.
    public Task WriteFriendAsync(ConnectorCommandRecord command, ConnectorCommandState state, FriendCommandResultPayload result, TimeProvider time, CancellationToken stop)
        => StopBoundedWrite.RunAsync(
            write => _commands.UpdateConnectorCommandAsync(
                command.OrganizationId,
                command.Id,
                state,
                JsonSerializer.Serialize(result, ConnectorCommandJsonContext.Default.FriendCommandResultPayload),
                write),
            time,
            stop);

    // Terminal results never carry the QR image.
    public Task FinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result)
        => this.FinishWithinAsync(command, state, result, CancellationToken.None);

    // The same write under a limit the stop started.
    public async Task FinishWithinAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result, CancellationToken write)
    {
        await this.WriteAsync(command, state, result with { QrImageBase64 = null }, write).ConfigureAwait(false);
        _logger.CommandFinished(command.Id, command.Kind, state);
    }

    // The last write of a command the stop ended. It never throws: an exception here must not give the command back.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A lost write leaves the command running to expire; it is logged.")]
    public async Task TryFinishStoppedAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result, TimeProvider time, CancellationToken stop)
    {
        try
        {
            await StopBoundedWrite.RunAsync(write => this.FinishWithinAsync(command, state, result, write), time, stop).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
        }
    }

    // The provider call succeeded and its outcome could not be written: the same as unknown.
    public void ReportUnrecorded(ConnectorCommandRecord command, Exception failure)
    {
        _logger.CommandCrashed(ErrorDescription.Of(failure), command.Id);
        this.ReportOutcomeUnknown(command);
    }

    // The stop ended a provider call, or lost the write after it: the command stays running until it expires, and is never run again.
    public void ReportOutcomeUnknown(ConnectorCommandRecord command)
        => _logger.CommandOutcomeUnknown(command.Id, command.Kind);

    // The result row keeps only a code; the operator needs to know what failed.
    public void ReportProviderFailure(ConnectorCommandRecord command, Exception failure)
        => _logger.CommandProviderFailed(ErrorDescription.Of(failure), command.Id);

    public async Task TryFinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result)
    {
        try
        {
            await this.FinishAsync(command, state, result).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
        }
    }
}
