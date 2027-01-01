// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Runs the disconnect and reconnect commands of one channel account.</summary>
internal sealed class ZaloAccountCommandHandler
{
    private readonly IChannelAccountStore _accounts;
    private readonly IZaloRuntimeController _runtimes;
    private readonly ZaloAccountAuditor _auditor;
    private readonly ZaloCommandResultWriter _results;

    public ZaloAccountCommandHandler(
        IChannelAccountStore accounts,
        IZaloRuntimeController runtimes,
        ZaloAccountAuditor auditor,
        ZaloCommandResultWriter results)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(auditor);
        ArgumentNullException.ThrowIfNull(results);
        _accounts = accounts;
        _runtimes = runtimes;
        _auditor = auditor;
        _results = results;
    }

    public async Task DisconnectAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } accountId)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_required")).ConfigureAwait(false);
            return;
        }

        // Fail closed: the account must belong to the command's organization before anything is stopped.
        if (await _accounts.GetChannelAccountAsync(command.OrganizationId, accountId, ct).ConfigureAwait(false) is null)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_found")).ConfigureAwait(false);
            return;
        }

        await _runtimes.StopAsync(accountId, ct).ConfigureAwait(false);
        await _accounts.SetChannelAccountStateAsync(command.OrganizationId, accountId, ChannelAccountState.Disabled, "disconnected", ct).ConfigureAwait(false);
        await _auditor.RecordAsync(command, AuditAction.ChannelAccountDisconnected, accountId, ct).ConfigureAwait(false);
        await _results.FinishAsync(command, ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("disconnected", null, 0, accountId, null, null)).ConfigureAwait(false);
    }

    public async Task ReconnectAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } accountId)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_required")).ConfigureAwait(false);
            return;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(command.OrganizationId, accountId, ct).ConfigureAwait(false);
        if (account is not { State: ChannelAccountState.Degraded })
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, accountId, null, "not_degraded")).ConfigureAwait(false);
            return;
        }

        bool started = await _runtimes.StartAsync(command.OrganizationId, accountId, false, ct).ConfigureAwait(false);
        await _results.FinishAsync(
            command,
            started ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            new ConnectorCommandResultPayload(started ? "reconnecting" : "failed", null, 0, accountId, null, started ? null : _runtimes.IsAwaitingListenerEnd(accountId) ? "listener_unavailable" : "uid_in_use")).ConfigureAwait(false);
    }
}
