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
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Satellites.Runtime;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Runs the QR login of a Zalo account and its cancellation. QR images live only in non-terminal results.</summary>
internal sealed class ZaloLoginCommandHandler
{
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(2);

    private readonly IChannelAccountStore _accounts;
    private readonly IZaloClientFactory _clients;
    private readonly IZaloSessionApi _api;
    private readonly SessionMaterialProtector _protector;
    private readonly IZaloRuntimeController _runtimes;
    private readonly ZaloAccountAuditor _auditor;
    private readonly ZaloCommandResultWriter _results;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly ZaloProxyFactory? _proxies;
    private readonly IEgressProxyStore? _proxyAssignments;
    private readonly ConcurrentDictionary<(OrganizationId Organization, MemberId Member), CancellationTokenSource> _inFlight = new();

    public ZaloLoginCommandHandler(
        IChannelAccountStore accounts,
        IZaloClientFactory clients,
        IZaloSessionApi api,
        SessionMaterialProtector protector,
        IZaloRuntimeController runtimes,
        ZaloAccountAuditor auditor,
        ZaloCommandResultWriter results,
        TimeProvider time,
        ILogger logger,
        TimeSpan? callTimeout = null,
        ZaloProxyFactory? proxies = null,
        IEgressProxyStore? proxyAssignments = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(auditor);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _accounts = accounts;
        _clients = clients;
        _api = api;
        _protector = protector;
        _runtimes = runtimes;
        _auditor = auditor;
        _results = results;
        _time = time;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
        _logger = logger;
        _proxies = proxies;
        _proxyAssignments = proxyAssignments;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a cancelled provider call raised, the stop ended the sign-in.")]
    public async Task StartAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        // Nothing was asked of Zalo yet: after a stop the command goes back to pending.
        ct.ThrowIfCancellationRequested();
        LoginProgress progress = new();
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _inFlight[(command.OrganizationId, command.RequestedByMemberId)] = cts;
        IZaloClient? client = null;
        ZaloEgressProxy? proxy = null;
        try
        {
            // The whole sign-in (QR, confirmation and the listener after it) uses one proxy, or none.
            (proxy, Guid? chosenProxyId, Guid? usedProxyId) = await this.OpenProxyAsync(command, cts.Token).ConfigureAwait(false);
            client = _clients.Create(proxy);
            ZaloQrSession qr = await ProviderCall.ReadAsync(_callTimeout, _time, client.StartQrLoginAsync, cts.Token).ConfigureAwait(false);
            await _results.WriteAsync(
                command,
                ConnectorCommandState.Running,
                ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Pending) with { QrImageBase64 = qr.QrImageBase64, ExpiresAtUnixMs = qr.ExpiresAt.ToUnixTimeMilliseconds() },
                cts.Token).ConfigureAwait(false);

            ZaloLoginStatus last = ZaloLoginStatus.Pending;
            string? displayName = null;
            while (true)
            {
                // A poll answers at once with the state the library holds: the wait for the person runs inside the library.
                ZaloLoginState state = await ProviderCall.ReadAsync(
                    _callTimeout,
                    _time,
                    call => client.PollQrStatusAsync(qr.SessionId, call),
                    cts.Token).ConfigureAwait(false);
                displayName = state.DisplayName ?? displayName;
                if (state.Status != last && state.Status == ZaloLoginStatus.Scanned)
                {
                    await _results.WriteAsync(
                        command,
                        ConnectorCommandState.Running,
                        ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Scanned) with { DisplayName = displayName },
                        cts.Token).ConfigureAwait(false);
                }

                last = state.Status;
                switch (state.Status)
                {
                    case ZaloLoginStatus.Pending:
                    case ZaloLoginStatus.Scanned:
                        await Task.Delay(s_pollInterval, _time, cts.Token).ConfigureAwait(false);
                        continue;
                    case ZaloLoginStatus.Connected:
                        await this.CompleteLoginAsync(command, client, qr.SessionId, displayName, progress, proxy, chosenProxyId, usedProxyId, ct).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Expired:
                        await _results.FinishAsync(command, ConnectorCommandState.Expired, ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Expired)).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Declined:
                    case ZaloLoginStatus.Failed:
                    case ZaloLoginStatus.NotFound:
                    default:
                        // The operator has no other trace of why the scan came to nothing. The failure holds codes and type names, no text.
                        _logger.LoginRefused(
                            command.Id,
                            state.Status,
                            state.Failure?.Step,
                            state.Failure?.ErrorCode,
                            state.Failure?.HttpStatus,
                            state.Failure?.ErrorType);

                        // The library does not tell a broken proxy from a refusal: look at the proxy itself.
                        string? cause = state.Status == ZaloLoginStatus.Failed && proxy is not null && !await IsWorkingAsync(proxy, cts.Token).ConfigureAwait(false)
                            ? ConnectorCommandReasons.ProxyUnavailable
                            : ZaloSignInReason.Of(state.Failure);
                        await _results.FinishAsync(
                            command,
                            ConnectorCommandState.Failed,
                            ConnectorCommandResultPayload.Of(state.Status.ToString().ToLowerInvariant()) with { Reason = cause }).ConfigureAwait(false);
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Cancelled, ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Cancelled)).ConfigureAwait(false);
        }
        catch (ProviderCallTimedOutException)
        {
            await this.FinishFailedAsync(command, proxy is not null && !await IsWorkingAsync(proxy, ct).ConfigureAwait(false) ? ConnectorCommandReasons.ProxyUnavailable : ConnectorCommandReasons.ProviderUnreachable).ConfigureAwait(false);
        }
        catch (ZaloProxyUnavailableException)
        {
            await this.FinishFailedAsync(command, ConnectorCommandReasons.ProxyUnavailable).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && proxy is not null && ZaloProxyUnavailableException.IsTransportFailure(ex))
        {
            _logger.ProxyLoginFailed(ErrorDescription.Of(ex), command.Id);
            await this.FinishFailedAsync(command, ConnectorCommandReasons.ProxyUnavailable).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cts.IsCancellationRequested && !progress.Stored && ZaloSignInReason.Of(ex) is { } reason)
        {
            // Before anything was stored, the provider or the way to it ended the sign-in. Codes and type names only.
            ZaloApiException? answer = ex as ZaloApiException;
            _logger.LoginRefused(command.Id, ZaloLoginStatus.Failed, null, answer?.Code, answer?.HttpStatus, ex.GetType().Name);
            await this.FinishFailedAsync(command, proxy is not null && !await IsWorkingAsync(proxy, ct).ConfigureAwait(false) ? ConnectorCommandReasons.ProxyUnavailable : reason).ConfigureAwait(false);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // A scan may take minutes: the stop ends it at once. Once the session is stored the sign-in is not "cancelled":
            // a connecting account is resumed by the next start.
            (ConnectorCommandState state, ConnectorCommandResultPayload result) = progress switch
            {
                { Connecting: true } => (ConnectorCommandState.Succeeded, ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Connected, progress.AccountId) with { DisplayName = progress.AccountName }),
                { Stored: true } => (ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.Stopped, progress.AccountId) with { DisplayName = progress.AccountName }),
                _ => (ConnectorCommandState.Cancelled, ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Cancelled)),
            };
            await _results.TryFinishStoppedAsync(command, state, result, _time, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _inFlight.TryRemove(new KeyValuePair<(OrganizationId, MemberId), CancellationTokenSource>((command.OrganizationId, command.RequestedByMemberId), cts));
            (client as IDisposable)?.Dispose();
            proxy?.Dispose();
        }
    }

    private Task FinishFailedAsync(ConnectorCommandRecord command, string reason)
        => _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(reason));

    // An existing account signs in through its own assignment; a new one through the proxy the command names.
    private async Task<(ZaloEgressProxy? Proxy, Guid? ChosenProxyId, Guid? UsedProxyId)> OpenProxyAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        Guid? chosen = null;
        Guid? proxyId;
        if (command.ChannelAccountId is { } targetId)
        {
            ChannelAccountRecord? target = await _accounts.GetChannelAccountAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false);
            proxyId = target?.EgressProxyId;
        }
        else
        {
            // A request that cannot be read is not known to name no proxy.
            chosen = proxyId = (ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.BeginLoginRequest)
                ?? throw new ZaloProxyUnavailableException()).ProxyId;
        }

        if (proxyId is not { } id)
        {
            return (null, null, null);
        }

        return _proxies is null
            ? throw new ZaloProxyUnavailableException()
            : (await _proxies.OpenAsync(command.OrganizationId, id, ct).ConfigureAwait(false), chosen, id);
    }

    private static async Task<bool> IsWorkingAsync(ZaloEgressProxy proxy, CancellationToken ct)
        => proxy.Address is { } address
            && await ZaloProxyProbe.RunAsync(proxy.Kind, address, proxy.Credential, ct).ConfigureAwait(false) == Contracts.Omnichannel.Proxies.EgressProxyCheckOutcome.Works;

    // A cancel matches the in-flight QR login of the same requester in the same organization.
    public async Task CancelAsync(ConnectorCommandRecord command)
    {
        bool found = _inFlight.TryGetValue((command.OrganizationId, command.RequestedByMemberId), out CancellationTokenSource? target);
        if (found)
        {
            await target!.CancelAsync().ConfigureAwait(false);
        }

        await _results.FinishAsync(
            command,
            found ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            found ? ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Cancelled) : ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.NoLoginInProgress)).ConfigureAwait(false);
    }

    private async Task CompleteLoginAsync(
        ConnectorCommandRecord command,
        IZaloClient client,
        Guid qrSessionId,
        string? displayName,
        LoginProgress progress,
        ZaloEgressProxy? proxy,
        Guid? chosenProxyId,
        Guid? usedProxyId,
        CancellationToken ct)
    {
        ZaloSessionMaterial? confirmed = await this.ConfirmSessionAsync(command, client, qrSessionId, proxy, usedProxyId, ct).ConfigureAwait(false);
        if (confirmed is null)
        {
            return;
        }

        (Guid Id, string Name, bool Relogin)? account = await this.ResolveAccountAsync(command, confirmed, displayName, chosenProxyId, ct).ConfigureAwait(false);
        if (account is not { } resolved)
        {
            return;
        }

        // Assigned before the session is stored, so the listener that starts next already uses it.
        if (resolved.Relogin && chosenProxyId is { } proxyId && !await this.AssignProxyAsync(command, resolved.Id, proxyId, ct).ConfigureAwait(false))
        {
            await this.FinishFailedAsync(command, ConnectorCommandReasons.ProxyUnavailable).ConfigureAwait(false);
            return;
        }

        await this.StoreAndStartAsync(command, confirmed, resolved.Id, resolved.Name, resolved.Relogin, progress, ct).ConfigureAwait(false);
    }

    private async Task<bool> AssignProxyAsync(ConnectorCommandRecord command, Guid accountId, Guid proxyId, CancellationToken ct)
    {
        EgressProxyChange change = await _proxyAssignments!
            .SetChannelAccountProxyAsync(command.OrganizationId, accountId, proxyId, command.RequestedByMemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return change is EgressProxyChange.Applied or EgressProxyChange.Unchanged;
    }

    // Returns null when the command was already finished as failed.
    private async Task<ZaloSessionMaterial?> ConfirmSessionAsync(ConnectorCommandRecord command, IZaloClient client, Guid qrSessionId, ZaloEgressProxy? proxy, Guid? usedProxyId, CancellationToken ct)
    {
        ZaloSessionMaterial? material = client.ConsumePendingMaterial(qrSessionId);
        if (material is null)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.MaterialMissing)).ConfigureAwait(false);
            return null;
        }

        // The scan took a while: an existing account may have been given another proxy since its sign-in began.
        if (command.ChannelAccountId is { } targetId
            && (await _accounts.GetChannelAccountAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false))?.EgressProxyId != usedProxyId)
        {
            throw new ZaloProxyUnavailableException();
        }

        // "No proxy" for a scanned account that already has one: the uid is known now, so from here on its own proxy is used.
        using ZaloEgressProxy? assigned = proxy is null && command.ChannelAccountId is null
            ? await this.OpenAssignedProxyAsync(command.OrganizationId, material.Uid, ct).ConfigureAwait(false)
            : null;
        ZaloEgressProxy? through = proxy ?? assigned;
        ZaloSession session;
        try
        {
            session = await ProviderCall.ReadAsync(_callTimeout, _time, call => _api.LoginWithSessionAsync(material, through, call), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or ProviderCallTimedOutException
            && !(through is not null && ZaloProxyUnavailableException.IsTransportFailure(ex)))
        {
            _results.ReportProviderFailure(command, ex);

            // A refusal means that the session cannot be used; no answer says nothing about the session, only maybe about the proxy.
            string reason = ZaloSignInReason.Of(ex) != ConnectorCommandReasons.ProviderUnreachable ? ConnectorCommandReasons.LoginFailed
                : through is not null && !await IsWorkingAsync(through, ct).ConfigureAwait(false) ? ConnectorCommandReasons.ProxyUnavailable
                : ConnectorCommandReasons.ProviderUnreachable;
            await this.FinishFailedAsync(command, reason).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && assigned is not null && ZaloSignInReason.Of(ex) is not null)
        {
            // The account's own proxy lives only here, so it is looked at here.
            if (!ZaloProxyUnavailableException.IsTransportFailure(ex) && await IsWorkingAsync(assigned, ct).ConfigureAwait(false))
            {
                throw;
            }

            _logger.ProxyLoginFailed(ErrorDescription.Of(ex), command.Id);
            throw new ZaloProxyUnavailableException();
        }

        return session.Material;
    }

    private async Task<ZaloEgressProxy?> OpenAssignedProxyAsync(OrganizationId organizationId, string uid, CancellationToken ct)
    {
        ChannelAccountRecord? existing = await _accounts.FindChannelAccountByExternalUidAsync(organizationId, ChannelKind.ZaloPersonal, uid, ct).ConfigureAwait(false);
        return existing?.EgressProxyId is not { } id
            ? null
            : _proxies is null
                ? throw new ZaloProxyUnavailableException()
                : await _proxies.OpenAsync(organizationId, id, ct).ConfigureAwait(false);
    }

    // Finds the account row of the scanned uid or creates it. Returns null when the command was already finished.
    private async Task<(Guid Id, string Name, bool Relogin)?> ResolveAccountAsync(
        ConnectorCommandRecord command,
        ZaloSessionMaterial confirmed,
        string? displayName,
        Guid? chosenProxyId,
        CancellationToken ct)
    {
        ChannelAccountRecord? existing;
        if (command.ChannelAccountId is { } targetId)
        {
            existing = await _accounts.GetChannelAccountAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.AccountNotFound)).ConfigureAwait(false);
                return null;
            }

            if (!string.Equals(existing.ExternalAccountUid, confirmed.Uid, StringComparison.Ordinal))
            {
                // Refuse a silent account swap: the new material is discarded and nothing stored is touched.
                await _results.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.AccountMismatch, targetId) with { Reason = ConnectorCommandReasons.UidMismatch }).ConfigureAwait(false);
                return null;
            }
        }
        else
        {
            // A scan of a Zalo account that already has a row in this organization restores that row, so its
            // conversations stay attached and the unique uid index is never violated.
            existing = await _accounts.FindChannelAccountByExternalUidAsync(command.OrganizationId, ChannelKind.ZaloPersonal, confirmed.Uid, ct).ConfigureAwait(false);
        }

        Guid accountId;
        string accountName;
        bool relogin = existing is not null;
        if (existing is not null)
        {
            accountId = existing.Id;
            accountName = existing.DisplayName;
        }
        else
        {
            accountId = Guid.CreateVersion7();
            accountName = string.IsNullOrWhiteSpace(displayName) ? "Zalo" : displayName;
            ChannelAccountRecord created = new()
            {
                OrganizationId = command.OrganizationId,
                Id = accountId,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = accountName,
                ExternalAccountUid = confirmed.Uid,
                State = ChannelAccountState.Connecting,
                CreatedByMemberId = command.RequestedByMemberId,
                EgressProxyId = chosenProxyId,
            };

            // With a proxy the row exists only together with its assignment: none may be left that would connect directly.
            if (chosenProxyId is null)
            {
                _ = await _accounts.UpsertChannelAccountAsync(created, ct).ConfigureAwait(false);
            }
            else if (!await _accounts.TryCreateProxiedChannelAccountAsync(created, ct).ConfigureAwait(false))
            {
                await this.FinishFailedAsync(command, ConnectorCommandReasons.ProxyUnavailable).ConfigureAwait(false);
                return null;
            }
        }

        return (accountId, accountName, relogin);
    }

    private async Task StoreAndStartAsync(
        ConnectorCommandRecord command,
        ZaloSessionMaterial confirmed,
        Guid accountId,
        string accountName,
        bool relogin,
        LoginProgress progress,
        CancellationToken ct)
    {
        progress.AccountId = accountId;
        progress.AccountName = accountName;
        byte[] blob = _protector.Protect(command.OrganizationId, accountId, confirmed);

        // The scan is done: a stop from here on must not leave stored material without its state and audit row.
        await StopBoundedWrite.RunAsync(
            async write =>
            {
                await _accounts.SaveSessionMaterialAsync(command.OrganizationId, accountId, blob, confirmed.Uid, accountName, write).ConfigureAwait(false);
                progress.Stored = true;
                await _accounts.SetChannelAccountStateAsync(command.OrganizationId, accountId, ChannelAccountState.Connecting, relogin ? "relogin" : string.Empty, write).ConfigureAwait(false);
                progress.Connecting = true;
                await _auditor.RecordAsync(command, relogin ? AuditAction.ChannelAccountRelogin : AuditAction.ChannelAccountConnected, accountId, write).ConfigureAwait(false);
            },
            _time,
            ct).ConfigureAwait(false);

        // After a stop no session is opened: the account is connecting, and the next start's sweep resumes it.
        bool started = ct.IsCancellationRequested
            || await _runtimes.StartAsync(command.OrganizationId, accountId, relogin, ct).ConfigureAwait(false);
        if (!started)
        {
            // Material is stored; the supervisor sweep retries the start while the account stays connecting.
            await _results.FinishAsync(
                command,
                ConnectorCommandState.Failed,
                ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.ListenerUnavailable, accountId) with { DisplayName = accountName }).ConfigureAwait(false);
            return;
        }

        await _results.FinishAsync(
            command,
            ConnectorCommandState.Succeeded,
            ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Connected, accountId) with { DisplayName = accountName }).ConfigureAwait(false);
    }

    // How far a confirmed scan got, for the result of a sign-in the stop ended.
    private sealed class LoginProgress
    {
        public Guid AccountId { get; set; }

        public string? AccountName { get; set; }

        public bool Stored { get; set; }

        public bool Connecting { get; set; }
    }
}
