// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Runs the seen and recall commands of one conversation thread.</summary>
internal sealed class ZaloThreadCommandHandler
{
    private readonly IChannelMessageStateStore _states;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly TimeProvider _time;
    private readonly ZaloCommandResultWriter _results;
    private readonly TimeSpan _callTimeout;

    public ZaloThreadCommandHandler(
        IChannelMessageStateStore states,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        TimeProvider time,
        ZaloCommandResultWriter results,
        TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(results);
        _states = states;
        _api = api;
        _sessions = sessions;
        _time = time;
        _results = results;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    // Seen is best-effort: an expired command makes no provider call and a failure is never retried.
    public async Task MarkSeenAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await _results.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
            return;
        }

        ThreadActionRequest? request = ParseRequest(command.ResultJson);
        ZaloSession? session = command.ChannelAccountId is { } accountId ? _sessions?.GetSession(accountId) : null;
        if (request is null || string.IsNullOrEmpty(request.ThreadId) || string.IsNullOrEmpty(request.MsgId))
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "invalid_request")).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(request.Kind, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal), AgentOutboundAction.Seen))
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "group_not_supported")).ConfigureAwait(false);
            return;
        }

        if (session is null)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_active")).ConfigureAwait(false);
            return;
        }

        bool called = false;
        try
        {
            ConnectorCommandState state = ConnectorCommandState.Succeeded;
            ConnectorCommandResultPayload result = new("seen", null, 0, null, null, null);
            try
            {
                _ = await ProviderCall.RunAsync(
                    _callTimeout,
                    _time,
                    async call =>
                    {
                        called = true;
                        await _api.SendSeenAsync(session, request.ThreadId, ZaloThreadTypes.ForKind(request.Kind), request.MsgId, call).ConfigureAwait(false);
                        return true;
                    },
                    ct).ConfigureAwait(false);
            }
            catch (ProviderCallTimedOutException)
            {
                // Zalo may have taken the marker: not known, so nothing is written and it is never sent again.
                _results.ReportOutcomeUnknown(command);
                return;
            }
            catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException)
            {
                _results.ReportProviderFailure(command, ex);
                state = ConnectorCommandState.Failed;
                result = new("failed", null, 0, null, null, "provider_error");
            }

            await StopBoundedWrite.RunAsync(write => _results.FinishWithinAsync(command, state, result, write), _time, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (called && ct.IsCancellationRequested)
        {
            _results.ReportOutcomeUnknown(command);
        }
    }

    // Recall is at-most-once: a timeout may have reached Zalo; the message then stays un-recalled in Nx.
    public async Task RecallAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await _results.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
            return;
        }

        ThreadActionRequest? request = ParseRequest(command.ResultJson);
        if (request is null || string.IsNullOrEmpty(request.ThreadId) || string.IsNullOrEmpty(request.MsgId) || string.IsNullOrEmpty(request.CliMsgId))
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "invalid_request")).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(request.Kind, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal), AgentOutboundAction.Recall))
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "group_not_supported")).ConfigureAwait(false);
            return;
        }

        ZaloSession? session = command.ChannelAccountId is { } accountId ? _sessions?.GetSession(accountId) : null;
        if (session is null || command.ChannelAccountId is not { } account)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_active")).ConfigureAwait(false);
            return;
        }

        bool called = false;
        try
        {
            try
            {
                _ = await ProviderCall.RunAsync(
                    _callTimeout,
                    _time,
                    async call =>
                    {
                        called = true;
                        await _api.UndoMessageAsync(session, request.ThreadId, ZaloThreadTypes.ForKind(request.Kind), request.MsgId, request.CliMsgId, call).ConfigureAwait(false);
                        return true;
                    },
                    ct).ConfigureAwait(false);
            }
            catch (ProviderCallTimedOutException)
            {
                // Zalo may have recalled the message: not known, so nothing is written and the recall is never made again.
                _results.ReportOutcomeUnknown(command);
                return;
            }
            catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException)
            {
                _results.ReportProviderFailure(command, ex);
                await StopBoundedWrite.RunAsync(
                    write => _results.FinishWithinAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "provider_error"), write),
                    _time,
                    ct).ConfigureAwait(false);
                return;
            }

            await this.RecordRecallAsync(command, account, request.ThreadId, request.MsgId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (called && ct.IsCancellationRequested)
        {
            _results.ReportOutcomeUnknown(command);
        }
    }

    // Zalo has recalled the message. A write that fails now must not end the command as failed, or the agent would repeat it.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the write raised, the provider call succeeded.")]
    private async Task RecordRecallAsync(ConnectorCommandRecord command, Guid account, string threadId, string msgId, CancellationToken ct)
    {
        try
        {
            await StopBoundedWrite.RunAsync(
                async write => _ = await _states.MarkRecalledByProviderIdAsync(command.OrganizationId, account, threadId, msgId, _time.GetUtcNow(), write).ConfigureAwait(false),
                _time,
                ct).ConfigureAwait(false);
            await StopBoundedWrite.RunAsync(
                write => _results.FinishWithinAsync(command, ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("recalled", null, 0, null, null, null), write),
                _time,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _results.ReportUnrecorded(command, ex);
        }
    }

    private static ThreadActionRequest? ParseRequest(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.ThreadActionRequest);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
