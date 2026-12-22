// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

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
            JsonSerializer.Serialize(result, OmnichannelPayloadJsonContext.Default.ConnectorCommandResultPayload),
            ct);

    // Terminal results never carry the QR image.
    public async Task FinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result)
    {
        await this.WriteAsync(command, state, result with { QrImageBase64 = null }, CancellationToken.None).ConfigureAwait(false);
        _logger.CommandFinished(command.Id, command.Kind, state);
    }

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
