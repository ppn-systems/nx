// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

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
    private readonly CallerAccessGuard _guard;
    private readonly ChannelFriendRequestSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ChannelFriendRequestService"/>.</summary>
    public ChannelFriendRequestService(
        IChannelAccountStore accounts,
        IChannelFriendRequestStore friends,
        IConnectorCommandStore commands,
        CallerAccessGuard guard,
        ChannelFriendRequestSettings settings,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _friends = friends;
        _commands = commands;
        _guard = guard;
        _settings = settings;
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
    public async Task<ChannelFriendRequestOutcome> GetOutcomeAsync(RequestContext context, Guid requestId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelFriendRequestSend, ct).ConfigureAwait(false);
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

    private async Task<ChannelFriendRequestStarted> StartAsync(
        RequestContext context,
        Guid channelAccountId,
        ChannelFriendRequestKind kind,
        string? rawPhone,
        Guid lookupRequestId,
        string? rawGreeting,
        CancellationToken ct)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelFriendRequestSend, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ChannelFriendRequestStarted(gate, ChannelFriendRequestRefusal.None, Guid.Empty);
        }

        if (!_settings.Enabled)
        {
            return this.Refuse(context, OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff);
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return this.Refuse(context, OpStatus.NotFound, ChannelFriendRequestRefusal.None);
        }

        if (!ChannelCapabilitiesTable.For(account.Kind).FriendRequests)
        {
            return this.Refuse(context, OpStatus.Invalid, ChannelFriendRequestRefusal.CapabilityUnsupported);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return this.Refuse(context, OpStatus.Conflict, ChannelFriendRequestRefusal.AccountNotActive);
        }

        _ = await this.ExpireStaleAsync(context.OrganizationId, account.Id, ct).ConfigureAwait(false);

        DateTimeOffset now = _time.GetUtcNow();
        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(context.OrganizationId, account.Id, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (streak.LastBlockedAt is DateTimeOffset lastBlocked
            && now < lastBlocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            return this.Refuse(context, OpStatus.RateLimited, ChannelFriendRequestRefusal.AccountPaused);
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
                _settings.DailyCap,
                now,
                ct).ConfigureAwait(false);
        switch (reservation)
        {
            case ChannelFriendReservation.Reserved:
                break;
            case ChannelFriendReservation.DailyCapReached:
                return this.Refuse(context, OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached);
            case ChannelFriendReservation.CooldownActive:
                return this.Refuse(context, OpStatus.RateLimited, ChannelFriendRequestRefusal.CooldownActive);
            case ChannelFriendReservation.AccountNotFound:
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
