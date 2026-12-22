// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Runs the QR login of a Zalo account and its cancellation. QR images live only in non-terminal results.</summary>
internal sealed class ZaloLoginCommandHandler
{
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(2);

    // A Zalo QR code lives for about 100 s. The expiry the provider states is compared with this machine's clock, so it is not trusted past this.
    private static readonly TimeSpan s_maxQrValidity = TimeSpan.FromMinutes(5);

    private readonly IChannelAccountStore _accounts;
    private readonly IZaloClientFactory _clients;
    private readonly IZaloSessionApi _api;
    private readonly SessionMaterialProtector _protector;
    private readonly IZaloRuntimeController _runtimes;
    private readonly ZaloAccountAuditor _auditor;
    private readonly ZaloCommandResultWriter _results;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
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
        TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(auditor);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(time);
        _accounts = accounts;
        _clients = clients;
        _api = api;
        _protector = protector;
        _runtimes = runtimes;
        _auditor = auditor;
        _results = results;
        _time = time;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a cancelled provider call raised, the stop ended the sign-in.")]
    public async Task StartAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        // Nothing was asked of Zalo yet: after a stop the command goes back to pending.
        ct.ThrowIfCancellationRequested();
        LoginProgress progress = new();
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _inFlight[(command.OrganizationId, command.RequestedByMemberId)] = cts;
        IZaloClient client = _clients.Create(null);
        bool scanning = false;
        try
        {
            ZaloQrSession qr = await ProviderCall.ReadAsync(_callTimeout, _time, client.StartQrLoginAsync, cts.Token).ConfigureAwait(false);
            await _results.WriteAsync(
                command,
                ConnectorCommandState.Running,
                new ConnectorCommandResultPayload("pending", qr.QrImageBase64, qr.ExpiresAt.ToUnixTimeMilliseconds(), null, null, null),
                cts.Token).ConfigureAwait(false);

            ZaloLoginStatus last = ZaloLoginStatus.Pending;
            string? displayName = null;
            while (true)
            {
                // A poll waits for a person, so it may last as long as the QR code is valid, and the call limit beyond that.
                TimeSpan left = qr.ExpiresAt - _time.GetUtcNow();
                left = TimeSpan.FromTicks(Math.Clamp(left.Ticks, 0, s_maxQrValidity.Ticks));
                scanning = true;
                ZaloLoginState state = await ProviderCall.ReadAsync(
                    left + _callTimeout,
                    _time,
                    call => client.PollQrStatusAsync(qr.SessionId, call),
                    cts.Token).ConfigureAwait(false);
                scanning = false;
                displayName = state.DisplayName ?? displayName;
                if (state.Status != last && state.Status == ZaloLoginStatus.Scanned)
                {
                    await _results.WriteAsync(
                        command,
                        ConnectorCommandState.Running,
                        new ConnectorCommandResultPayload("scanned", null, 0, null, displayName, null),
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
                        await this.CompleteLoginAsync(command, client, qr.SessionId, displayName, progress, ct).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Expired:
                        await _results.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Declined:
                    case ZaloLoginStatus.Failed:
                    case ZaloLoginStatus.NotFound:
                    default:
                        await _results.FinishAsync(
                            command,
                            ConnectorCommandState.Failed,
                            new ConnectorCommandResultPayload(state.Status.ToString().ToLowerInvariant(), null, 0, null, null, null)).ConfigureAwait(false);
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Cancelled, new ConnectorCommandResultPayload("cancelled", null, 0, null, null, null)).ConfigureAwait(false);
        }
        catch (ProviderCallTimedOutException)
        {
            // A poll gives up only after the QR code ran out.
            await _results.FinishAsync(
                command,
                scanning ? ConnectorCommandState.Expired : ConnectorCommandState.Failed,
                new ConnectorCommandResultPayload(scanning ? "expired" : "failed", null, 0, null, null, scanning ? null : "login_failed")).ConfigureAwait(false);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // A scan may take minutes: the stop ends it at once. Once the session is stored the sign-in is not "cancelled":
            // a connecting account is resumed by the next start.
            (ConnectorCommandState state, ConnectorCommandResultPayload result) = progress switch
            {
                { Connecting: true } => (ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("connected", null, 0, progress.AccountId, progress.AccountName, null)),
                { Stored: true } => (ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, progress.AccountId, progress.AccountName, "stopped")),
                _ => (ConnectorCommandState.Cancelled, new ConnectorCommandResultPayload("cancelled", null, 0, null, null, null)),
            };
            await _results.TryFinishStoppedAsync(command, state, result, _time, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _inFlight.TryRemove(new KeyValuePair<(OrganizationId, MemberId), CancellationTokenSource>((command.OrganizationId, command.RequestedByMemberId), cts));
            (client as IDisposable)?.Dispose();
        }
    }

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
            new ConnectorCommandResultPayload(found ? "cancelled" : "failed", null, 0, null, null, found ? null : "no_login_in_progress")).ConfigureAwait(false);
    }

    private async Task CompleteLoginAsync(
        ConnectorCommandRecord command,
        IZaloClient client,
        Guid qrSessionId,
        string? displayName,
        LoginProgress progress,
        CancellationToken ct)
    {
        ZaloSessionMaterial? confirmed = await this.ConfirmSessionAsync(command, client, qrSessionId, ct).ConfigureAwait(false);
        if (confirmed is null)
        {
            return;
        }

        (Guid Id, string Name, bool Relogin)? account = await this.ResolveAccountAsync(command, confirmed, displayName, ct).ConfigureAwait(false);
        if (account is not { } resolved)
        {
            return;
        }

        await this.StoreAndStartAsync(command, confirmed, resolved.Id, resolved.Name, resolved.Relogin, progress, ct).ConfigureAwait(false);
    }

    // Returns null when the command was already finished as failed.
    private async Task<ZaloSessionMaterial?> ConfirmSessionAsync(ConnectorCommandRecord command, IZaloClient client, Guid qrSessionId, CancellationToken ct)
    {
        ZaloSessionMaterial? material = client.ConsumePendingMaterial(qrSessionId);
        if (material is null)
        {
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "material_missing")).ConfigureAwait(false);
            return null;
        }

        ZaloSession session;
        try
        {
            session = await ProviderCall.ReadAsync(_callTimeout, _time, call => _api.LoginWithSessionAsync(material, null, call), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or ProviderCallTimedOutException)
        {
            _results.ReportProviderFailure(command, ex);
            await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "login_failed")).ConfigureAwait(false);
            return null;
        }

        return session.Material;
    }

    // Finds the account row of the scanned uid or creates it. Returns null when the command was already finished.
    private async Task<(Guid Id, string Name, bool Relogin)?> ResolveAccountAsync(
        ConnectorCommandRecord command,
        ZaloSessionMaterial confirmed,
        string? displayName,
        CancellationToken ct)
    {
        ChannelAccountRecord? existing;
        if (command.ChannelAccountId is { } targetId)
        {
            existing = await _accounts.GetChannelAccountAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_found")).ConfigureAwait(false);
                return null;
            }

            if (!string.Equals(existing.ExternalAccountUid, confirmed.Uid, StringComparison.Ordinal))
            {
                // Refuse a silent account swap: the new material is discarded and nothing stored is touched.
                await _results.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("account_mismatch", null, 0, targetId, null, "uid_mismatch")).ConfigureAwait(false);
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
            _ = await _accounts.UpsertChannelAccountAsync(
                new ChannelAccountRecord
                {
                    OrganizationId = command.OrganizationId,
                    Id = accountId,
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = accountName,
                    ExternalAccountUid = confirmed.Uid,
                    State = ChannelAccountState.Connecting,
                    CreatedByMemberId = command.RequestedByMemberId,
                },
                ct).ConfigureAwait(false);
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
                new ConnectorCommandResultPayload("failed", null, 0, accountId, accountName, "listener_unavailable")).ConfigureAwait(false);
            return;
        }

        await _results.FinishAsync(
            command,
            ConnectorCommandState.Succeeded,
            new ConnectorCommandResultPayload("connected", null, 0, accountId, accountName, null)).ConfigureAwait(false);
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
