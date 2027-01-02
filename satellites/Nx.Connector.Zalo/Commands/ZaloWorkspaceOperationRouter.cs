// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Connector.Zalo.Commands.Directory;
using Nx.Connector.Zalo.Commands.Groups;
using Nx.Connector.Zalo.Commands.Messaging;
using Nx.Connector.Zalo.Commands.Tools;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Omnichannel.Accounts;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Routes <see cref="ConnectorCommandKind.RunWorkspaceOperation"/> to the four domain handlers.</summary>
internal sealed class ZaloWorkspaceOperationRouter
{
    private readonly ZaloOperationCommandSupport _support;
    private readonly ZaloRichMessagingCommandHandler _richMessaging;
    private readonly ZaloConversationToolsCommandHandler _tools;
    private readonly ZaloGroupManagementCommandHandler _groups;
    private readonly ZaloDirectoryAndVoipCommandHandler _directory;

    public ZaloWorkspaceOperationRouter(
        ZaloOperationCommandSupport support,
        ZaloRichMessagingCommandHandler richMessaging,
        ZaloConversationToolsCommandHandler tools,
        ZaloGroupManagementCommandHandler groups,
        ZaloDirectoryAndVoipCommandHandler directory)
    {
        ArgumentNullException.ThrowIfNull(support);
        ArgumentNullException.ThrowIfNull(richMessaging);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(directory);
        _support = support;
        _richMessaging = richMessaging;
        _tools = tools;
        _groups = groups;
        _directory = directory;
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ChannelWorkspaceCommandRequest? req = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.ChannelWorkspaceCommandRequest);
        if (req is null || !Enum.IsDefined((ChannelWorkspaceOperationKind)req.Operation))
        {
            await _support.WriteFailureAsync(command, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        (ZaloSession? session, string? error) = await _support.ResolveActiveSessionAsync(command, ct).ConfigureAwait(false);
        if (session is null)
        {
            await _support.WriteFailureAsync(command, error!).ConfigureAwait(false);
            return;
        }

        ChannelWorkspaceOperationKind kind = (ChannelWorkspaceOperationKind)req.Operation;
        _ = await _support.ExecuteAsync(
            command,
            token =>
            {
                if (kind <= ChannelWorkspaceOperationKind.ListTenorStickers)
                {
                    return _richMessaging.ExecuteAsync(command, session, kind, req, token);
                }

                if (kind <= ChannelWorkspaceOperationKind.DisposeSyncV2Session)
                {
                    return _tools.ExecuteAsync(session, kind, req, token);
                }

                return kind <= ChannelWorkspaceOperationKind.DeleteGroupInviteBox
                    ? _groups.ExecuteAsync(command, session, kind, req, token)
                    : _directory.ExecuteAsync(session, kind, req, token);
            },
            ct).ConfigureAwait(false);
    }
}
