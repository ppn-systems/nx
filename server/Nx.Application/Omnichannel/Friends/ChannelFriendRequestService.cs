// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Application.Omnichannel.Friends;

/// <summary>
/// Manual friend lookup and friend request. The gates run in a fixed order and stop at the first failure; the organization
/// always comes from the authenticated <see cref="RequestContext"/>. The phone number is passed to nothing but the request
/// JSON of one short-lived connector command and is never logged, stored in a table or echoed.
/// </summary>
public sealed class ChannelFriendRequestService : IChannelFriendRequestService
{
    private readonly IChannelAccountStore _accounts;
    private readonly IChannelFriendRequestStore _friends;
    private readonly IConnectorCommandStore _commands;
    private readonly IAuditLogWriter _audit;
    private readonly CallerAccessGuard _guard;
    private readonly ChannelFriendRequestSettings _settings;
    private readonly IChannelFriendInviteStore _invites;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ChannelFriendRequestService"/>.</summary>
    public ChannelFriendRequestService(
        IChannelAccountStore accounts,
        IChannelFriendRequestStore friends,
        IConnectorCommandStore commands,
        IAuditLogWriter audit,
        CallerAccessGuard guard,
        ChannelFriendRequestSettings settings,
        IChannelFriendInviteStore invites,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(invites);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _friends = friends;
        _commands = commands;
        _audit = audit;
        _guard = guard;
        _settings = settings;
        _invites = invites;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<ChannelFriendRequestStarted> StartFindByPhoneAsync(RequestContext context, Guid channelAccountId, string phone, CancellationToken ct = default)
        => this.StartAsync(context, channelAccountId, ChannelFriendRequestKind.Lookup, phone, Guid.Empty, null, ct);

    /// <inheritdoc />
    public Task<ChannelFriendRequestStarted> StartSendAsync(RequestContext context, Guid channelAccountId, Guid lookupRequestId, string? greeting, CancellationToken ct = default)
        => this.StartAsync(context, channelAccountId, ChannelFriendRequestKind.Send, null, lookupRequestId, greeting, ct);

    /// <inheritdoc />
    public async Task<ChannelFriendRequestStarted> StartUndoAsync(RequestContext context, Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default)
    {
        (ChannelAccountRecord? account, ChannelFriendRequestStarted? refused, DateTimeOffset now) = await this.GateAccountAsync(context, channelAccountId, ct).ConfigureAwait(false);
        if (refused is not null || account is null)
        {
            return refused ?? new ChannelFriendRequestStarted(OpStatus.NotFound, ChannelFriendRequestRefusal.None, Guid.Empty);
        }

        // Any member holding the permission may withdraw: the target must match the stored Sent row of this channel account in the caller's organization.
        ChannelFriendRequestRecord? target = sendRequestId == Guid.Empty
            ? null
            : await _friends.GetAsync(context.OrganizationId, sendRequestId, ct).ConfigureAwait(false);
        if (target is null
            || target.Kind != ChannelFriendRequestKind.Send
            || target.Status != ChannelFriendRequestStatus.Sent
            || target.ChannelAccountId != account.Id
            || string.IsNullOrEmpty(target.ProviderUserId))
        {
            return this.Refuse(context, OpStatus.NotFound, ChannelFriendRequestRefusal.UndoTargetMissing);
        }

        string providerUserId = target.ProviderUserId;
        Guid id = Guid.CreateVersion7();
        ChannelFriendReservation reservation = await _friends
            .TryReserveUndoAsync(
                new ChannelFriendRequestRecord
                {
                    OrganizationId = context.OrganizationId,
                    Id = id,
                    ChannelAccountId = account.Id,
                    Kind = ChannelFriendRequestKind.Undo,
                    Status = ChannelFriendRequestStatus.Pending,
                    ProviderUserId = providerUserId,
                    RelatedRequestId = sendRequestId,
                    RequestedByMemberId = context.MemberId,
                    CreatedAt = now,
                    UpdatedAt = now,
                },
                StartedAudit(context, AuditAction.FriendRequestWithdrawn, account.Id, id, now),
                now,
                ct).ConfigureAwait(false);
        if (reservation != ChannelFriendReservation.Reserved)
        {
            return this.Refuse(
                context,
                OpStatus.NotFound,
                reservation == ChannelFriendReservation.TargetNotUndoable ? ChannelFriendRequestRefusal.UndoTargetMissing : ChannelFriendRequestRefusal.None);
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = id,
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.UndoFriendRequest,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildRequestJson(null, providerUserId, null),
                ExpiresAt = now + ChannelFriendRequestPolicy.CommandLifetime,
            },
            ct).ConfigureAwait(false);

        _logger.FriendRequestStarted(context.OrganizationId.Value, context.MemberId.Value, id, (byte)ChannelFriendRequestKind.Undo);
        return new ChannelFriendRequestStarted(OpStatus.Ok, ChannelFriendRequestRefusal.None, id);
    }

    /// <inheritdoc />
    public async Task<ChannelFriendRequestOutcome> GetOutcomeAsync(RequestContext context, Guid requestId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelFriendRequestSend, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ChannelFriendRequestOutcome(gate, ChannelFriendRequestStatus.Pending, string.Empty, string.Empty);
        }

        ChannelFriendRequestRecord? row = requestId == Guid.Empty
            ? null
            : await _friends.GetAsync(context.OrganizationId, requestId, ct).ConfigureAwait(false);
        if (row is null || row.RequestedByMemberId != context.MemberId)
        {
            return new ChannelFriendRequestOutcome(OpStatus.NotFound, ChannelFriendRequestStatus.Pending, string.Empty, string.Empty);
        }

        if (row.Status == ChannelFriendRequestStatus.Pending
            && await this.ExpireStaleAsync(context.OrganizationId, row.ChannelAccountId, ct).ConfigureAwait(false) > 0)
        {
            row = await _friends.GetAsync(context.OrganizationId, requestId, ct).ConfigureAwait(false) ?? row;
        }

        string displayName = string.Empty;
        if (row.Status == ChannelFriendRequestStatus.Found)
        {
            ConnectorCommandRecord? command = await _commands
                .GetConnectorCommandAsync(context.OrganizationId, requestId, ct)
                .ConfigureAwait(false);
            displayName = ReadDisplayName(command?.ResultJson);
        }

        return new ChannelFriendRequestOutcome(OpStatus.Ok, row.Status, displayName, row.ErrorCode ?? string.Empty);
    }

    // Lazy Host-side expiry: an unanswered command (connector offline) is expired and its phone payload overwritten without the connector.
    private Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        => _friends.ExpireStaleAsync(
            organizationId,
            channelAccountId,
            _time.GetUtcNow(),
            ChannelFriendRequestPolicy.CommandLifetime,
            ChannelFriendRequestPolicy.ExpiryGrace,
            ct);

    private static string ReadDisplayName(string? resultJson)
    {
        if (string.IsNullOrEmpty(resultJson))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(resultJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("displayName", out JsonElement name)
                && name.ValueKind == JsonValueKind.String)
            {
                return name.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // An unreadable result simply has no display name.
        }

        return string.Empty;
    }

    private static string BuildRequestJson(string? phone, string? providerUserId, string? greeting)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            if (phone is not null)
            {
                writer.WriteString("phone", phone);
            }

            if (providerUserId is not null)
            {
                writer.WriteString("providerUserId", providerUserId);
            }

            if (greeting is not null)
            {
                writer.WriteString("greeting", greeting);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private ChannelFriendRequestStarted Refuse(RequestContext context, OpStatus status, ChannelFriendRequestRefusal refusal)
    {
        _logger.FriendRequestRefused(context.OrganizationId.Value, context.MemberId.Value, (byte)refusal);
        return new ChannelFriendRequestStarted(status, refusal, Guid.Empty);
    }

    // Ids only: never the phone number, the provider user id, a name or the greeting.
    private static AuditLogEntry StartedAudit(RequestContext context, AuditAction action, Guid channelAccountId, Guid requestId, DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: AuditDetail.FriendRequest(channelAccountId, requestId),
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: channelAccountId);

    // A rate-limit refusal (cap, cooldown, pause) reserves nothing, so its audit row is appended on its own.
    private async Task<ChannelFriendRequestStarted> RefuseAuditedAsync(
        RequestContext context,
        Guid channelAccountId,
        ChannelFriendRequestRefusal refusal,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await _audit
            .AppendAsync(
                context.OrganizationId,
                AuditLogEntry.Create(
                    context.OrganizationId,
                    context.MemberId,
                    AuditAction.FriendAttemptRefused,
                    now,
                    detailJson: AuditDetail.FriendAttemptRefused(channelAccountId, (int)refusal),
                    targetKind: AuditTargetKind.ChannelAccount,
                    targetId: channelAccountId),
                ct)
            .ConfigureAwait(false);
        return this.Refuse(context, OpStatus.RateLimited, refusal);
    }

    // Gates 1-7 shared by every start: permission, kill switch, account, capability, active state, lazy expiry, block pause.
    private async Task<(ChannelAccountRecord? Account, ChannelFriendRequestStarted? Refused, DateTimeOffset Now)> GateAccountAsync(
        RequestContext context,
        Guid channelAccountId,
        CancellationToken ct)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelFriendRequestSend, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return (null, new ChannelFriendRequestStarted(gate, ChannelFriendRequestRefusal.None, Guid.Empty), default);
        }

        if (!_settings.Enabled)
        {
            return (null, this.Refuse(context, OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff), default);
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return (null, this.Refuse(context, OpStatus.NotFound, ChannelFriendRequestRefusal.None), default);
        }

        if (!ChannelCapabilitiesTable.For(account.Kind).FriendRequests)
        {
            return (null, this.Refuse(context, OpStatus.Invalid, ChannelFriendRequestRefusal.CapabilityUnsupported), default);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return (null, this.Refuse(context, OpStatus.Conflict, ChannelFriendRequestRefusal.AccountNotActive), default);
        }

        _ = await this.ExpireStaleAsync(context.OrganizationId, account.Id, ct).ConfigureAwait(false);

        DateTimeOffset now = _time.GetUtcNow();
        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(context.OrganizationId, account.Id, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (streak.LastBlockedAt is DateTimeOffset lastBlocked
            && now < lastBlocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            return (null, await this.RefuseAuditedAsync(context, account.Id, ChannelFriendRequestRefusal.AccountPaused, now, ct).ConfigureAwait(false), default);
        }

        return (account, null, now);
    }

    private async Task<ChannelFriendRequestStarted> StartAsync(
        RequestContext context,
        Guid channelAccountId,
        ChannelFriendRequestKind kind,
        string? rawPhone,
        Guid lookupRequestId,
        string? rawGreeting,
        CancellationToken ct)
    {
        (ChannelAccountRecord? account, ChannelFriendRequestStarted? refused, DateTimeOffset now) = await this.GateAccountAsync(context, channelAccountId, ct).ConfigureAwait(false);
        if (refused is not null || account is null)
        {
            return refused ?? new ChannelFriendRequestStarted(OpStatus.NotFound, ChannelFriendRequestRefusal.None, Guid.Empty);
        }

        string? phoneDigits = null;
        string? greeting = null;
        string? providerUserId = null;
        if (kind == ChannelFriendRequestKind.Lookup)
        {
            if (!ChannelFriendRequestPolicy.TryNormalizePhone(rawPhone, out string digits))
            {
                return this.Refuse(context, OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidPhone);
            }

            phoneDigits = digits;
        }
        else
        {
            if (!ChannelFriendRequestPolicy.TryNormalizeGreeting(rawGreeting, out greeting))
            {
                return this.Refuse(context, OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidGreeting);
            }

            ChannelFriendRequestRecord? lookup = lookupRequestId == Guid.Empty
                ? null
                : await _friends.GetAsync(context.OrganizationId, lookupRequestId, ct).ConfigureAwait(false);
            if (lookup is null
                || lookup.Kind != ChannelFriendRequestKind.Lookup
                || lookup.Status != ChannelFriendRequestStatus.Found
                || lookup.ChannelAccountId != account.Id
                || lookup.RequestedByMemberId != context.MemberId
                || lookup.UpdatedAt < now - ChannelFriendRequestPolicy.LookupValidity
                || string.IsNullOrEmpty(lookup.ProviderUserId))
            {
                return this.Refuse(context, OpStatus.NotFound, ChannelFriendRequestRefusal.LookupMissing);
            }

            providerUserId = lookup.ProviderUserId;

            // Sent to somebody who has asked, the request would count as accepting theirs: that is answered on its card.
            if (await _invites.HasOpenCardAsync(context.OrganizationId, account.Id, providerUserId, ct).ConfigureAwait(false))
            {
                return this.Refuse(context, OpStatus.Conflict, ChannelFriendRequestRefusal.FriendRequestOpen);
            }
        }

        Guid id = Guid.CreateVersion7();
        ChannelFriendReservation reservation = await _friends
            .TryReserveAsync(
                new ChannelFriendRequestRecord
                {
                    OrganizationId = context.OrganizationId,
                    Id = id,
                    ChannelAccountId = account.Id,
                    Kind = kind,
                    Status = ChannelFriendRequestStatus.Pending,
                    ProviderUserId = providerUserId,
                    RelatedRequestId = kind == ChannelFriendRequestKind.Send ? lookupRequestId : null,
                    RequestedByMemberId = context.MemberId,
                    CreatedAt = now,
                    UpdatedAt = now,
                },
                StartedAudit(
                    context,
                    kind == ChannelFriendRequestKind.Lookup ? AuditAction.FriendLookupStarted : AuditAction.FriendRequestStarted,
                    account.Id,
                    id,
                    now),
                _settings.DailyCap,
                now,
                ct).ConfigureAwait(false);
        switch (reservation)
        {
            case ChannelFriendReservation.Reserved:
                break;
            case ChannelFriendReservation.DailyCapReached:
                return await this.RefuseAuditedAsync(context, account.Id, ChannelFriendRequestRefusal.DailyCapReached, now, ct).ConfigureAwait(false);
            case ChannelFriendReservation.CooldownActive:
                return await this.RefuseAuditedAsync(context, account.Id, ChannelFriendRequestRefusal.CooldownActive, now, ct).ConfigureAwait(false);
            case ChannelFriendReservation.AccountNotFound:
            case ChannelFriendReservation.TargetNotUndoable:
            default:
                return this.Refuse(context, OpStatus.NotFound, ChannelFriendRequestRefusal.None);
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = id,
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = kind == ChannelFriendRequestKind.Lookup ? ConnectorCommandKind.FindUserByPhone : ConnectorCommandKind.SendFriendRequest,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildRequestJson(phoneDigits, providerUserId, greeting),
                ExpiresAt = now + ChannelFriendRequestPolicy.CommandLifetime,
            },
            ct).ConfigureAwait(false);

        _logger.FriendRequestStarted(context.OrganizationId.Value, context.MemberId.Value, id, (byte)kind);
        return new ChannelFriendRequestStarted(OpStatus.Ok, ChannelFriendRequestRefusal.None, id);
    }
}
