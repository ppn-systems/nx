// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Records the audit row of a channel account change made by a connector command.</summary>
internal sealed class ZaloAccountAuditor
{
    private readonly IChannelAccountAuditStore? _audit;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public ZaloAccountAuditor(
        IChannelAccountAuditStore? audit,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _audit = audit;
        _time = time;
        _logger = logger;
    }

    // Audits the real outcome of a connect, relogin or disconnect. The row carries ids only (see IChannelAccountAuditStore).
    // A failed write is logged and never fails or retries the command: the account change has already been applied.
    public async Task RecordAsync(ConnectorCommandRecord command, AuditAction action, Guid accountId, CancellationToken ct)
    {
        if (_audit is null)
        {
            return;
        }

        try
        {
            await _audit
                .RecordChannelAccountEventAsync(command.OrganizationId, command.RequestedByMemberId, action, accountId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.ChannelAccountAuditFailed(command.OrganizationId.Value, accountId, (byte)action, ErrorDescription.Of(ex));
        }
    }
}
