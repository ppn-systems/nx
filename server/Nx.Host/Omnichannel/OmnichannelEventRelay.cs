// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Persistence;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Relays connector-driven changes to agents: login progress (to the requesting administrator only),
/// channel account status changes, outbound delivery-state changes, and contacts whose picture or name the connector wrote. Driven purely by notifications;
/// all state is re-read from the tables. The message sync returns only newer messages, so a delivery-state, recall or
/// reaction change that is not relayed does not reach a client that already holds the message.
/// </summary>
internal sealed class OmnichannelEventRelay
{
    /// <summary>How many organizations are relayed at once.</summary>
    public const int MaxParallelOrganizations = 4;

    /// <summary>How many different notifications of one channel may wait for one organization before more are dropped.</summary>
    public const int MaxWaitingPerChannel = 256;

    /// <summary>
    /// The same limit for <see cref="NotificationChannels.Delivery"/>: far higher, because clients do not recover a dropped delivery
    /// change. Only a pathological backlog reaches it.
    /// </summary>
    public const int MaxWaitingDeliveries = 16384;

    /// <summary>A relay that runs longer than this gives its slot to other organizations, as far as a slow slot is free.</summary>
    public static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(2);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IChannelMessageStore _messages;
    private readonly IPostgresNotificationListener _listener;
    private readonly IConversationRealtimeNotifier _realtime;
    private readonly IChannelAccountRealtimeNotifier _accountEvents;
    private readonly IConversationMarkerStore _markers;
    private readonly IInboxStore _inbox;
    private readonly IContactRealtimeNotifier _contacts;
    private readonly ILogger _logger;
    private readonly IChannelPollActionStore _pollActions;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="OmnichannelEventRelay"/>.</summary>
    public OmnichannelEventRelay(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IChannelMessageStore messages,
        IPostgresNotificationListener listener,
        IConversationRealtimeNotifier realtime,
        IChannelAccountRealtimeNotifier accountEvents,
        IConversationMarkerStore markers,
        IInboxStore inbox,
        IContactRealtimeNotifier contacts,
        ILogger logger,
        IChannelPollActionStore pollActions,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(accountEvents);
        ArgumentNullException.ThrowIfNull(markers);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(contacts);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(pollActions);

        _accounts = accounts;
        _commands = commands;
        _messages = messages;
        _listener = listener;
        _realtime = realtime;
        _accountEvents = accountEvents;
        _markers = markers;
        _inbox = inbox;
        _contacts = contacts;
        _logger = logger;
        _pollActions = pollActions;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using OrganizationDispatchQueue queue = new(
            MaxParallelOrganizations,
            static channel => string.Equals(channel, NotificationChannels.Delivery, StringComparison.Ordinal) ? MaxWaitingDeliveries : MaxWaitingPerChannel,
            SlowAfter,
            _time,
            (organizationId, channel, count) => _logger.RelayNotificationsDropped(organizationId.Value, channel, count));
        try
        {
            await _listener
                .RunAsync(
                    [NotificationChannels.CommandResult, NotificationChannels.Account, NotificationChannels.Delivery, NotificationChannels.MarkerChanged, NotificationChannels.Contact, NotificationChannels.Poll, NotificationChannels.FriendInvite, NotificationChannels.LiveSignal],
                    (channel, payload, token) => this.DispatchAsync(queue, channel, payload, token),
                    static _ => Task.CompletedTask,
                    ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }

        await queue.WhenIdleAsync().ConfigureAwait(false);
    }

    /// <summary>Maps a connector's reason string to what the requester is told; an unknown one says nothing more.</summary>
    internal static QrLoginFailure MapFailure(string? reason)
        => reason switch
        {
            ConnectorCommandReasons.ProxyUnavailable => QrLoginFailure.ProxyUnavailable,
            ConnectorCommandReasons.ProviderUnreachable => QrLoginFailure.ZaloUnreachable,
            ConnectorCommandReasons.ProviderRefused => QrLoginFailure.ZaloRefused,
            ConnectorCommandReasons.MaterialMissing or ConnectorCommandReasons.LoginFailed => QrLoginFailure.SessionNotConfirmed,
            ConnectorCommandReasons.ListenerUnavailable => QrLoginFailure.StartingLater,
            ConnectorCommandReasons.AccountNotFound => QrLoginFailure.AccountGone,
            ConnectorCommandReasons.Stopped => QrLoginFailure.Interrupted,
            _ => QrLoginFailure.None,
        };

    /// <summary>Maps a connector status string to a login progress; <see langword="null"/> when it is not a QR login status.</summary>
    internal static QrLoginStatus? MapStatus(string? status)
        => status?.ToLowerInvariant() switch
        {
            ConnectorCommandStatuses.Starting => QrLoginStatus.Starting,
            ConnectorCommandStatuses.Pending => QrLoginStatus.Pending,
            ConnectorCommandStatuses.Scanned => QrLoginStatus.Scanned,
            ConnectorCommandStatuses.Connected => QrLoginStatus.Connected,
            ConnectorCommandStatuses.Expired => QrLoginStatus.Expired,
            ConnectorCommandStatuses.Declined => QrLoginStatus.Declined,
            ConnectorCommandStatuses.Failed => QrLoginStatus.Failed,
            ConnectorCommandStatuses.LoginNotFound => QrLoginStatus.NotFound,
            ConnectorCommandStatuses.Cancelled => QrLoginStatus.Cancelled,
            ConnectorCommandStatuses.AccountMismatch => QrLoginStatus.AccountMismatch,
            _ => null,
        };

    /// <summary>Handles one notification (public for deterministic tests).</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failing relay must not stop the listener; the failure is logged.")]
    public async Task OnNotificationAsync(string channel, string payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(payload);

        string[] parts = payload.Split(':');
        if (parts.Length < 2 || !TryReadOrganization(payload, out OrganizationId organizationId))
        {
            return;
        }

        try
        {
            if (string.Equals(channel, NotificationChannels.CommandResult, StringComparison.Ordinal)
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid commandId))
            {
                await this.RelayCommandResultAsync(organizationId, commandId, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.Account, StringComparison.Ordinal)
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid accountId))
            {
                await this.RelayAccountAsync(organizationId, accountId, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.Delivery, StringComparison.Ordinal)
                && parts.Length >= 3
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid conversationId)
                && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long seq))
            {
                await this.RelayDeliveryAsync(organizationId, conversationId, seq, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.MarkerChanged, StringComparison.Ordinal)
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid markerConversationId))
            {
                await this.RelayMarkerAsync(organizationId, markerConversationId, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.Contact, StringComparison.Ordinal)
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid contactId))
            {
                await this.RelayContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.Poll, StringComparison.Ordinal)
                && parts.Length >= 3
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid pollConversationId)
                && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long pollSeq))
            {
                await this.RelayPollAsync(organizationId, pollConversationId, pollSeq, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.FriendInvite, StringComparison.Ordinal)
                && parts.Length >= 3
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid inviteConversationId)
                && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long inviteSeq))
            {
                await this.RelayFriendInviteAsync(organizationId, inviteConversationId, inviteSeq, ct).ConfigureAwait(false);
            }
            else if (string.Equals(channel, NotificationChannels.LiveSignal, StringComparison.Ordinal)
                && parts.Length >= 6
                && Guid.TryParse(parts[1], CultureInfo.InvariantCulture, out Guid liveAccountId)
                && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int liveSignalKindInt)
                && Enum.IsDefined((ChannelLiveSignalKind)liveSignalKindInt)
                && long.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long liveOccurredAtUnixMs))
            {
                await this.RelayLiveSignalAsync(
                    organizationId,
                    liveAccountId,
                    parts[2],
                    (ChannelLiveSignalKind)liveSignalKindInt,
                    parts[4],
                    liveOccurredAtUnixMs,
                    ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RelayFailed(ex, channel);
        }
    }

    // The listener awaits this callback, so it only queues: one organization's notifications are relayed in arrival
    // order (which keeps the order within a conversation), and a slow organization does not hold back the others.
    // Every run re-reads the state, so equal waiting notifications are one. A dropped one is lost: in particular, sync
    // does not recover a delivery change. Limits are per channel, so that a flood of delivery changes cannot push out a
    // requester's login progress.
    private Task DispatchAsync(OrganizationDispatchQueue queue, string channel, string payload, CancellationToken ct)
    {
        if (TryReadOrganization(payload, out OrganizationId organizationId))
        {
            queue.Enqueue(organizationId, channel, payload, token => this.OnNotificationAsync(channel, payload, token), ct);
        }

        return Task.CompletedTask;
    }

    // Every payload starts with the organization id, followed by ':' and the ids of the changed row.
    private static bool TryReadOrganization(string payload, out OrganizationId organizationId)
    {
        int separator = payload.IndexOf(':', StringComparison.Ordinal);
        if (separator > 0 && Guid.TryParse(payload.AsSpan(0, separator), CultureInfo.InvariantCulture, out Guid id) && id != Guid.Empty)
        {
            organizationId = new OrganizationId(id);
            return true;
        }

        organizationId = default;
        return false;
    }

    private async Task RelayCommandResultAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct)
    {
        ConnectorCommandRecord? command = await _commands.GetConnectorCommandAsync(organizationId, commandId, ct).ConfigureAwait(false);
        if (command is { Kind: ConnectorCommandKind.LoadOlderHistory })
        {
            await this.RelayHistoryFetchFinishedAsync(organizationId, command, ct).ConfigureAwait(false);
            return;
        }

        if (command is { Kind: ConnectorCommandKind.ReadConversationPoll })
        {
            await this.RelayPollReadFinishedAsync(organizationId, command, ct).ConfigureAwait(false);
            return;
        }

        if (command is { Kind: ConnectorCommandKind.CreateConversationPoll or ConnectorCommandKind.VoteConversationPoll or ConnectorCommandKind.EndConversationPoll })
        {
            await this.RelayPollActionFinishedAsync(organizationId, command, ct).ConfigureAwait(false);
            return;
        }

        if (command is { Kind: ConnectorCommandKind.RunAccountOperation or ConnectorCommandKind.RunWorkspaceOperation })
        {
            await this.RelayOperationFinishedAsync(organizationId, command, ct).ConfigureAwait(false);
            return;
        }

        if (command is null
            || command.Kind != ConnectorCommandKind.BeginLogin
            || ChannelCapabilitiesTable.For(command.ChannelKind).Linking != AccountLinking.QrLogin)
        {
            return;
        }

        ConnectorCommandResultPayload? result;
        try
        {
            result = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload);
        }
        catch (JsonException)
        {
            return;
        }

        QrLoginStatus? progress = MapStatus(result?.Status);
        if (result is null || progress is null)
        {
            return;
        }

        // The QR image is a credential: it is relayed only while the login is pending and the command is running.
        string qr = progress == QrLoginStatus.Pending && command.State == ConnectorCommandState.Running
            ? result.QrImageBase64 ?? string.Empty
            : string.Empty;
        QrLoginUpdate update = new(
            command.Id,
            progress.Value,
            qr,
            result.ExpiresAtUnixMs,
            result.DisplayName ?? string.Empty,
            MapFailure(result.Reason));
        await _accountEvents
            .PublishQrLoginUpdatedAsync(organizationId, command.RequestedByMemberId, update, ct)
            .ConfigureAwait(false);
    }

    private async Task RelayOperationFinishedAsync(OrganizationId organizationId, ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.State is not (ConnectorCommandState.Succeeded or ConnectorCommandState.Failed or ConnectorCommandState.Expired))
        {
            return;
        }

        ChannelOperationCommandResult? parsed = null;
        if (!string.IsNullOrWhiteSpace(command.PayloadJson))
        {
            try
            {
                parsed = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ChannelOperationCommandResult);
            }
            catch (JsonException)
            {
                parsed = null;
            }
        }

#pragma warning disable IDE0072 // Non-terminal states return above; remaining states map to terminal outcomes.
        ChannelOperationState terminal = command.State switch
        {
            ConnectorCommandState.Succeeded => ChannelOperationState.Succeeded,
            ConnectorCommandState.Expired => ChannelOperationState.Expired,
            _ => ChannelOperationState.Failed,
        };
#pragma warning restore IDE0072

        List<ChannelOperationItemResult> items = [];
        if (parsed?.Items is { Length: > 0 })
        {
            for (int i = 0; i < parsed.Items.Length; i++)
            {
                ChannelOperationItemPayload item = parsed.Items[i];
                items.Add(new ChannelOperationItemResult(
                    item.Id,
                    item.SecondaryId,
                    item.Title,
                    item.Subtitle,
                    item.Detail,
                    item.Badge,
                    item.Count,
                    item.TimestampUnixMs,
                    item.Enabled));
            }
        }

        ChannelOperationOutcome outcome = new(
            Nx.Contracts.Common.OpStatus.Ok,
            command.Id,
            terminal,
            parsed?.SummaryCode ?? string.Empty,
            parsed?.TextResult ?? string.Empty,
            parsed?.NumberResult ?? 0,
            command.ChannelAccountId ?? Guid.Empty,
            parsed?.Reason ?? string.Empty,
            items);

        await _accountEvents
            .PublishChannelOperationFinishedAsync(organizationId, command.RequestedByMemberId, command.ChannelAccountId ?? Guid.Empty, outcome, ct)
            .ConfigureAwait(false);
    }

    private Task RelayLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string conversationIdText,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct)
    {
        if (Guid.TryParse(conversationIdText, CultureInfo.InvariantCulture, out Guid conversationId) && conversationId != Guid.Empty)
        {
            return _realtime.PublishChannelLiveSignalAsync(organizationId, channelAccountId, conversationId, kind, summaryCode, occurredAtUnixMs, ct);
        }

        return _accountEvents.PublishAccountLiveSignalAsync(organizationId, channelAccountId, kind, summaryCode, occurredAtUnixMs, ct);
    }

    // Sent once to the requester when a history fetch reaches a terminal state; the result carries codes only, never text.
    private async Task RelayHistoryFetchFinishedAsync(OrganizationId organizationId, ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.State is not (ConnectorCommandState.Succeeded or ConnectorCommandState.Failed or ConnectorCommandState.Expired or ConnectorCommandState.Cancelled))
        {
            return;
        }

        string? status = null;
        try
        {
            status = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload)?.Status;
        }
        catch (JsonException)
        {
            // An unreadable result is a failed fetch.
        }

        ConversationHistoryFetchOutcome outcome = status switch
        {
            ConnectorCommandStatuses.Loaded => ConversationHistoryFetchOutcome.Loaded,
            ConnectorCommandStatuses.Exhausted => ConversationHistoryFetchOutcome.Exhausted,
            ConnectorCommandStatuses.Throttled => ConversationHistoryFetchOutcome.Throttled,
            _ => ConversationHistoryFetchOutcome.Failed,
        };
        await _accountEvents
            .PublishConversationHistoryFetchFinishedAsync(organizationId, command.RequestedByMemberId, command.Id, outcome, ct)
            .ConfigureAwait(false);
    }

    // Sent once to the requester when a read reaches a terminal state; the result carries a code only.
    private async Task RelayPollReadFinishedAsync(OrganizationId organizationId, ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.State is not (ConnectorCommandState.Succeeded or ConnectorCommandState.Failed or ConnectorCommandState.Expired or ConnectorCommandState.Cancelled))
        {
            return;
        }

        string? status = null;
        try
        {
            status = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ConnectorCommandResultPayload)?.Status;
        }
        catch (JsonException)
        {
            // An unreadable result is a failed read.
        }

        ChannelPollReadOutcome outcome = status switch
        {
            ConnectorCommandStatuses.Ok => ChannelPollReadOutcome.Ok,
            ConnectorCommandStatuses.Throttled => ChannelPollReadOutcome.Throttled,
            _ => ChannelPollReadOutcome.Failed,
        };
        await _accountEvents
            .PublishChannelPollReadFinishedAsync(organizationId, command.RequestedByMemberId, command.Id, outcome, ct)
            .ConfigureAwait(false);
    }

    // The ledger row says how the act ended; the command's result is not read. Sent to the requester only, also a second time
    // when a later answer replaced "unknown".
    private async Task RelayPollActionFinishedAsync(OrganizationId organizationId, ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.State is not (ConnectorCommandState.Succeeded or ConnectorCommandState.Failed or ConnectorCommandState.Expired or ConnectorCommandState.Cancelled))
        {
            return;
        }

        ChannelPollActionRecord? row = await _pollActions.GetAsync(organizationId, command.Id, ct).ConfigureAwait(false);
        if (row is not null && row.Status != ChannelPollActionStatus.Pending)
        {
            await _accountEvents
                .PublishChannelPollActionFinishedAsync(organizationId, row.RequestedByMemberId, row.ClientRequestId, row.Kind, row.Status, ct)
                .ConfigureAwait(false);
        }
    }

    // The poll and not the message: clients count a pushed message as unread. A recalled message shows no poll any more.
    private async Task RelayPollAsync(OrganizationId organizationId, Guid conversationId, long seq, CancellationToken ct)
    {
        ChannelMessageRecord? message = await _messages
            .GetMessageBySeqAsync(organizationId, conversationId, seq, ct)
            .ConfigureAwait(false);
        if (message is { Poll: not null, RecalledAt: null })
        {
            await _realtime.PublishChannelPollChangedAsync(organizationId, message, ct).ConfigureAwait(false);
        }
    }

    // The card, then the conversation: a change of a card can change whether its person is still a stranger.
    private async Task RelayFriendInviteAsync(OrganizationId organizationId, Guid conversationId, long seq, CancellationToken ct)
    {
        ChannelMessageRecord? message = await _messages
            .GetMessageBySeqAsync(organizationId, conversationId, seq, ct)
            .ConfigureAwait(false);
        if (message?.FriendInvite is null)
        {
            return;
        }

        await _realtime.PublishChannelFriendInviteChangedAsync(organizationId, message, ct).ConfigureAwait(false);
        IReadOnlyList<ConversationSummary> rows = await _inbox
            .ListConversationSummariesAsync(organizationId, MemberId.Empty, [conversationId], ct)
            .ConfigureAwait(false);
        foreach (ConversationSummary row in rows)
        {
            await _realtime.PublishConversationChangedAsync(organizationId, row, ct).ConfigureAwait(false);
        }
    }

    private async Task RelayMarkerAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        ConversationMarkerState? state = await _markers.GetMarkerStateAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (state is not null)
        {
            await _realtime.PublishConversationMarkerChangedAsync(organizationId, conversationId, state, ct).ConfigureAwait(false);
        }
    }

    // The contact and its conversations, to the audiences of a contact an agent edited.
    private async Task RelayContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct)
    {
        ContactProfile? contact = await _inbox.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
        if (contact is null)
        {
            return;
        }

        IReadOnlyList<ConversationSummary> rows = await _inbox
            .ListConversationSummariesAsync(organizationId, MemberId.Empty, contact.ConversationIds, ct)
            .ConfigureAwait(false);
        await _contacts.PublishChannelContactChangedAsync(organizationId, contact, rows, ct).ConfigureAwait(false);
    }

    private async Task RelayAccountAsync(OrganizationId organizationId, Guid accountId, CancellationToken ct)
    {
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, accountId, ct).ConfigureAwait(false);
        if (account is not null)
        {
            await _accountEvents.PublishChannelAccountStatusChangedAsync(organizationId, account, ct).ConfigureAwait(false);
        }
    }

    private async Task RelayDeliveryAsync(OrganizationId organizationId, Guid conversationId, long seq, CancellationToken ct)
    {
        ChannelMessageRecord? message = await _messages
            .GetMessageBySeqAsync(organizationId, conversationId, seq, ct)
            .ConfigureAwait(false);
        if (message is not null && message.Direction != MessageDirection.InternalNote)
        {
            await _realtime.PublishChannelMessageAsync(organizationId, message, ct).ConfigureAwait(false);
        }
    }
}
