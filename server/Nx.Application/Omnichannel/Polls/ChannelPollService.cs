// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Application.Omnichannel.Polls;

/// <summary>
/// Queues the provider read behind the button of a poll. Nothing else starts one. The limits live in this instance, so exactly one
/// instance must exist per process (one organization lives on one node).
/// </summary>
public sealed class ChannelPollService : IChannelPollService
{
    /// <summary>Minimum spacing of reads of one poll.</summary>
    public static readonly TimeSpan PollSpacing = TimeSpan.FromSeconds(60);

    /// <summary>Lifetime of a queued read command.</summary>
    public static readonly TimeSpan CommandLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Most reads one channel account is asked for inside <see cref="AccountWindow"/>.</summary>
    public const int ReadsPerAccount = 6;

    /// <summary>The window of <see cref="ReadsPerAccount"/>.</summary>
    public static readonly TimeSpan AccountWindow = TimeSpan.FromMinutes(1);

    private const int MaxGateEntries = 20_000;

    private readonly IChannelMessageStore _messages;
    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IChannelPollActionStore _actions;
    private readonly CallerAccessGuard _guard;
    private readonly ChannelPollSettings _settings;
    private readonly TimeProvider _time;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, DateTimeOffset> _polls = [];
    private readonly Dictionary<Guid, Queue<DateTimeOffset>> _accountReads = [];

    /// <summary>Initializes a new <see cref="ChannelPollService"/>.</summary>
    public ChannelPollService(
        IChannelMessageStore messages,
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IChannelPollActionStore actions,
        CallerAccessGuard guard,
        ChannelPollSettings settings,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);

        _messages = messages;
        _accounts = accounts;
        _commands = commands;
        _actions = actions;
        _guard = guard;
        _settings = settings;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<RefreshChannelPollResult> RefreshAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Refused(gate);
        }

        if (conversationId == Guid.Empty || messageId == Guid.Empty)
        {
            return Refused(OpStatus.Invalid);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return Refused(OpStatus.NotFound);
        }

        ChannelMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null
            || message.ConversationId != conversationId
            || message.Poll is not { } poll
            || message.RecalledAt is not null
            || message.Body.Length == 0)
        {
            return Refused(OpStatus.NotFound);
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return Refused(OpStatus.NotFound);
        }

        if (conversation.Kind != ChannelConversationKind.Group || !ChannelCapabilitiesTable.For(account.Kind).Polls)
        {
            return Refused(OpStatus.Invalid);
        }

        if (!_settings.ReadEnabled || account.State != ChannelAccountState.Active)
        {
            return Refused(OpStatus.Unavailable);
        }

        DateTimeOffset now = _time.GetUtcNow();
        // An act on the poll with an unknown outcome is what the next read is for, so the window of the last read gives way to it.
        bool actUnknown = this.LastRead(messageId, now) is { } read
            && await _actions.HasUnknownActAsync(context.OrganizationId, conversationId, message.Seq, read, ct).ConfigureAwait(false);
        if (this.Acquire(messageId, account.Id, now, actUnknown) is { } refusal)
        {
            return new RefreshChannelPollResult(refusal, Guid.Empty, poll);
        }

        Guid commandId = Guid.CreateVersion7();
        bool queued = false;
        try
        {
            _ = await _commands.CreateConnectorCommandAsync(
                new ConnectorCommandRecord
                {
                    OrganizationId = context.OrganizationId,
                    Id = commandId,
                    ChannelKind = account.Kind,
                    ChannelAccountId = account.Id,
                    Kind = ConnectorCommandKind.ReadConversationPoll,
                    State = ConnectorCommandState.Pending,
                    RequestedByMemberId = context.MemberId,
                    ResultJson = BuildRequest(poll.ProviderPollId, conversationId, message.Seq),
                    ExpiresAt = now.Add(CommandLifetime),
                },
                ct).ConfigureAwait(false);
            queued = true;
        }
        finally
        {
            // Nothing was asked for: the next press must not answer "loaded just now".
            if (!queued)
            {
                this.Release(messageId, account.Id, now);
            }
        }

        return new RefreshChannelPollResult(OpStatus.Ok, commandId, poll);
    }

    private static RefreshChannelPollResult Refused(OpStatus status) => new(status, Guid.Empty, null);

    // Ids only. AOT-safe: no reflection serializer.
    private static string BuildRequest(long providerPollId, Guid conversationId, long seq)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("providerPollId", providerPollId);
            writer.WriteString("conversationId", conversationId);
            writer.WriteNumber("seq", seq);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // When the poll was last asked for, while that still holds back another read.
    private DateTimeOffset? LastRead(Guid messageId, DateTimeOffset now)
    {
        lock (_gate)
        {
            return _polls.TryGetValue(messageId, out DateTimeOffset last) && now - last < PollSpacing ? last : null;
        }
    }

    // Gives back the window of the poll and the read of the account that Acquire took at that time.
    private void Release(Guid messageId, Guid accountId, DateTimeOffset at)
    {
        lock (_gate)
        {
            if (_polls.TryGetValue(messageId, out DateTimeOffset last) && last == at)
            {
                _ = _polls.Remove(messageId);
            }

            if (_accountReads.TryGetValue(accountId, out Queue<DateTimeOffset>? reads))
            {
                List<DateTimeOffset> kept = [.. reads];
                _ = kept.Remove(at);
                _accountReads[accountId] = new Queue<DateTimeOffset>(kept);
            }
        }
    }

    // Null when a read may start, which is then recorded. Ok for a poll that was asked for just now (the stored state is the
    // answer), RateLimited when the account had its reads of the minute.
    private OpStatus? Acquire(Guid messageId, Guid accountId, DateTimeOffset now, bool actUnknown)
    {
        lock (_gate)
        {
            if (!actUnknown && _polls.TryGetValue(messageId, out DateTimeOffset last) && now - last < PollSpacing)
            {
                return OpStatus.Ok;
            }

            if (!_accountReads.TryGetValue(accountId, out Queue<DateTimeOffset>? reads))
            {
                _accountReads[accountId] = reads = new Queue<DateTimeOffset>();
            }

            while (reads.Count > 0 && now - reads.Peek() >= AccountWindow)
            {
                _ = reads.Dequeue();
            }

            if (reads.Count >= ReadsPerAccount)
            {
                return OpStatus.RateLimited;
            }

            if (_polls.Count >= MaxGateEntries)
            {
                foreach (Guid old in _polls.Where(pair => now - pair.Value >= PollSpacing).Select(static pair => pair.Key).ToArray())
                {
                    _ = _polls.Remove(old);
                }
            }

            _polls[messageId] = now;
            reads.Enqueue(now);
            return null;
        }
    }
}
