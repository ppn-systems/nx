// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Proxies;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Storage;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Shared helpers for Zalo operation command handlers (session resolution, media loading, bounded calls, and result writing).</summary>
internal sealed class ZaloOperationCommandSupport
{
    private const long MaxUploadBytes = 25L * 1024 * 1024;

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IZaloSessionProvider _sessions;
    private readonly IMediaObjectStore? _media;
    private readonly IMediaBlobStore? _blobs;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;

    public ZaloOperationCommandSupport(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IZaloSessionProvider sessions,
        IMediaObjectStore? media,
        IMediaBlobStore? blobs,
        TimeProvider time,
        TimeSpan callTimeout,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _accounts = accounts;
        _commands = commands;
        _sessions = sessions;
        _media = media;
        _blobs = blobs;
        _time = time;
        _callTimeout = callTimeout;
        _logger = logger;
    }

    public async Task<(ZaloSession? Session, string? ErrorReason)> ResolveActiveSessionAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } accountId)
        {
            return (null, ConnectorCommandReasons.AccountRequired);
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(command.OrganizationId, accountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return (null, ConnectorCommandReasons.AccountNotFound);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return (null, ConnectorCommandReasons.AccountNotActive);
        }

        ZaloSession? session = _sessions.GetSession(accountId);
        return session is null ? (null, ConnectorCommandReasons.AccountNotActive) : (session, null);
    }

    public async Task<(byte[]? Bytes, string FileName, string? ErrorReason)> LoadAttachmentBytesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct)
    {
        if (objectId == Guid.Empty || _media is null || _blobs is null)
        {
            return (null, string.Empty, ConnectorCommandReasons.InvalidRequest);
        }

        StorageObjectRecord? record = await _media.GetMediaObjectAsync(organizationId, objectId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return (null, string.Empty, ConnectorCommandReasons.NotFound);
        }

        byte[] bytes = await _blobs.GetAsync(record.ObjectKey, MaxUploadBytes, ct).ConfigureAwait(false);
        string fileName = string.IsNullOrWhiteSpace(record.OriginalFileName) ? "Media.bin" : record.OriginalFileName;
        return (bytes, fileName, null);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Command fault barrier maps provider and transport failures to neutral reason codes.")]
    public async Task<bool> ExecuteAsync(ConnectorCommandRecord command, Func<CancellationToken, Task<ChannelOperationCommandResult>> work, CancellationToken ct)
    {
        try
        {
            ChannelOperationCommandResult result = await ProviderCall.RunAsync(_callTimeout, _time, work, ct).ConfigureAwait(false);
            await this.WriteResultAsync(command, ConnectorCommandState.Succeeded, result).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
        catch (ProviderCallTimedOutException)
        {
            await this.WriteFailureAsync(command, ConnectorCommandReasons.ProviderUnreachable).ConfigureAwait(false);
            return false;
        }
        catch (ZaloProxyUnavailableException)
        {
            await this.WriteFailureAsync(command, ConnectorCommandReasons.ProxyUnavailable).ConfigureAwait(false);
            return false;
        }
        catch (ZaloApiException ex)
        {
            _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
            await this.WriteFailureAsync(command, ConnectorCommandReasons.ProviderError).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
            await this.WriteFailureAsync(command, ConnectorCommandReasons.ProviderUnreachable).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            await this.WriteFailureAsync(command, ConnectorCommandReasons.OperationFailed).ConfigureAwait(false);
            return false;
        }
    }

    public Task WriteFailureAsync(ConnectorCommandRecord command, string reason)
        => this.WriteResultAsync(command, ConnectorCommandState.Failed, new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: reason));

    public async Task WriteResultAsync(ConnectorCommandRecord command, ConnectorCommandState state, ChannelOperationCommandResult result)
    {
        string json = JsonSerializer.Serialize(result, ConnectorCommandJsonContext.Default.ChannelOperationCommandResult);
        await _commands.UpdateConnectorCommandAsync(command.OrganizationId, command.Id, state, json, CancellationToken.None).ConfigureAwait(false);
        _logger.CommandFinished(command.Id, command.Kind, state);
    }

    public static string MaskPhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim();
        return trimmed.Length >= 4 ? "***" + trimmed[^4..] : "***";
    }

    public static ZaloThreadType ThreadTypeOf(bool isGroup) => isGroup ? ZaloThreadType.Group : ZaloThreadType.User;
}
