// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>One thread-safe double for every omnichannel realtime notifier; records each publish for assertions.</summary>
public sealed class RecordingOmnichannelRealtimeNotifier :
    IConversationRealtimeNotifier,
    IContactRealtimeNotifier,
    IFollowUpRealtimeNotifier,
    ICatalogRealtimeNotifier,
    IRoutingRealtimeNotifier,
    IChannelAccountRealtimeNotifier
{
    private readonly System.Threading.Lock _gate = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(OrganizationId OrganizationId, ChannelMessageRecord Message)> _messages = [];
    private readonly List<(OrganizationId OrganizationId, ConversationSummary Conversation)> _conversations = [];
    private readonly List<(OrganizationId OrganizationId, ChannelAccountRecord Account)> _accounts = [];
    private readonly List<(OrganizationId OrganizationId, MemberId RequestedBy, QrLoginUpdate Update)> _qrUpdates = [];
    private readonly List<(OrganizationId OrganizationId, MemberId RequestedBy, Guid CommandId, ConversationHistoryFetchOutcome Outcome)> _historyFinished = [];
    private readonly List<(OrganizationId OrganizationId, Guid ChannelAccountId)> _routingSettings = [];
    private readonly List<(OrganizationId OrganizationId, AgentAvailabilityRow Agent)> _availability = [];
    private readonly List<(OrganizationId OrganizationId, IReadOnlyList<TagRecord> Tags)> _tagCatalogs = [];
    private readonly List<(OrganizationId OrganizationId, Guid ConversationId, IReadOnlyList<Guid> TagIds)> _taggedConversations = [];
    private readonly List<(OrganizationId OrganizationId, ConversationSummary Summary, IReadOnlyList<Guid> TagIds)> _taggedSummaries = [];
    private readonly List<(OrganizationId OrganizationId, QuickReplyScope Scope, MemberId? Owner)> _quickReplyChanges = [];
    private readonly List<(OrganizationId OrganizationId, ContactProfile Contact, IReadOnlyList<ConversationSummary> Conversations)> _contactChanges = [];
    private readonly List<(OrganizationId OrganizationId, Guid ConversationId, ConversationMarkerState State)> _markerChanges = [];

    private readonly List<(OrganizationId OrganizationId, Guid ConversationId, IReadOnlyList<Guid> Replaced)> _removals = [];

    /// <summary>Gets the published removals, with the assignees each change replaced.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, Guid ConversationId, IReadOnlyList<Guid> Replaced)> Removals
        => this.Snapshot(_removals);

    public Task<bool> PublishConversationRemovedAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _removals.Add((organizationId, conversationId, replacedAssigneeMemberIds));
        }

        this.SignalChange();
        return Task.FromResult(false);
    }

    private readonly List<(OrganizationId OrganizationId, Guid ContactId, FollowUpRecord? Open, IReadOnlyList<ConversationSummary> Conversations)> _followUpChanges = [];
    private readonly List<(OrganizationId OrganizationId, FollowUpRecord FollowUp)> _followUpsDue = [];

    /// <summary>Gets the published follow-up changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, Guid ContactId, FollowUpRecord? Open, IReadOnlyList<ConversationSummary> Conversations)> FollowUpChanges
        => this.Snapshot(_followUpChanges);

    /// <summary>Gets the follow-ups told as due.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, FollowUpRecord FollowUp)> FollowUpsDue
        => this.Snapshot(_followUpsDue);

    public Task PublishFollowUpChangedAsync(
        OrganizationId organizationId,
        Guid contactId,
        FollowUpRecord? open,
        IReadOnlyList<ConversationSummary> conversations,
        Guid addedBy,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _followUpChanges.Add((organizationId, contactId, open, conversations));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishFollowUpDueAsync(OrganizationId organizationId, FollowUpRecord followUp, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _followUpsDue.Add((organizationId, followUp));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    /// <summary>Gets the published contact changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ContactProfile Contact, IReadOnlyList<ConversationSummary> Conversations)> ContactChanges
        => this.Snapshot(_contactChanges);

    /// <summary>Gets the published conversation marker (pin, mute, manual unread) changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, Guid ConversationId, ConversationMarkerState State)> MarkerChanges
        => this.Snapshot(_markerChanges);

    /// <summary>Gets the published messages.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ChannelMessageRecord Message)> Messages
        => this.Snapshot(_messages);

    /// <summary>Gets the published conversation changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ConversationSummary Conversation)> Conversations
        => this.Snapshot(_conversations);

    /// <summary>Gets the published account status changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ChannelAccountRecord Account)> Accounts
        => this.Snapshot(_accounts);

    /// <summary>Gets the published QR login updates.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, MemberId RequestedBy, Guid CommandId, ConversationHistoryFetchOutcome Outcome)> HistoryFetchFinished
        => this.Snapshot(_historyFinished);

    public IReadOnlyList<(OrganizationId OrganizationId, MemberId RequestedBy, QrLoginUpdate Update)> QrUpdates
        => this.Snapshot(_qrUpdates);

    public Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _contactChanges.Add((organizationId, contact, conversations));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public async Task PublishMessageAndConversationAsync(
        OrganizationId organizationId,
        ChannelMessageRecord? message,
        ConversationSummary? conversation,
        CancellationToken ct = default)
    {
        if (message is not null)
        {
            await this.PublishChannelMessageAsync(organizationId, message, ct).ConfigureAwait(false);
        }

        if (conversation is not null)
        {
            await this.PublishConversationChangedAsync(organizationId, conversation, ct).ConfigureAwait(false);
        }
    }

    public Task PublishConversationMarkerChangedAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerState state, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _markerChanges.Add((organizationId, conversationId, state));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishChannelMessageAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _messages.Add((organizationId, message));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    public Task PublishConversationChangedAsync(OrganizationId organizationId, ConversationSummary conversation, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _conversations.Add((organizationId, conversation));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    /// <summary>Gets the published routing settings change notices.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> RoutingSettingsChanges
        => this.Snapshot(_routingSettings);

    /// <summary>Gets the published agent availability changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, AgentAvailabilityRow Agent)> AvailabilityChanges
        => this.Snapshot(_availability);

    public Task PublishRoutingSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _routingSettings.Add((organizationId, channelAccountId));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishAgentAvailabilityChangedAsync(OrganizationId organizationId, AgentAvailabilityRow agent, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _availability.Add((organizationId, agent));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishChannelAccountStatusChangedAsync(OrganizationId organizationId, ChannelAccountRecord account, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _accounts.Add((organizationId, account));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    public Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _qrUpdates.Add((organizationId, requestedByMemberId, update));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    public Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct)
    {
        lock (_gate)
        {
            _historyFinished.Add((organizationId, requestedByMemberId, commandId, outcome));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    public IReadOnlyList<(OrganizationId OrganizationId, IReadOnlyList<TagRecord> Tags)> TagCatalogs
        => this.Snapshot(_tagCatalogs);

    public IReadOnlyList<(OrganizationId OrganizationId, Guid ConversationId, IReadOnlyList<Guid> TagIds)> TaggedConversations
        => this.Snapshot(_taggedConversations);

    public IReadOnlyList<(OrganizationId OrganizationId, ConversationSummary Summary, IReadOnlyList<Guid> TagIds)> TaggedSummaries
        => this.Snapshot(_taggedSummaries);

    public IReadOnlyList<(OrganizationId OrganizationId, QuickReplyScope Scope, MemberId? Owner)> QuickReplyChanges
        => this.Snapshot(_quickReplyChanges);

    public Task PublishTagsChangedAsync(OrganizationId organizationId, IReadOnlyList<TagRecord> tags, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _tagCatalogs.Add((organizationId, tags));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishConversationTagsChangedAsync(
        OrganizationId organizationId,
        ConversationSummary conversation,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        lock (_gate)
        {
            _taggedConversations.Add((organizationId, conversation.Conversation.Id, tagIds));
            _taggedSummaries.Add((organizationId, conversation, tagIds));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _quickReplyChanges.Add((organizationId, scope, ownerMemberId));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    private readonly List<(OrganizationId OrganizationId, ChannelMessageRecord Message)> _pollChanges = [];
    private readonly List<(OrganizationId OrganizationId, MemberId RequestedBy, Guid CommandId, ChannelPollReadOutcome Outcome)> _pollReadsFinished = [];

    /// <summary>Gets the messages whose poll was published as changed.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ChannelMessageRecord Message)> PollChanges
        => this.Snapshot(_pollChanges);

    /// <summary>Gets the published ends of poll reads.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, MemberId RequestedBy, Guid CommandId, ChannelPollReadOutcome Outcome)> PollReadsFinished
        => this.Snapshot(_pollReadsFinished);

    public Task PublishChannelFriendInviteChangedAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishChannelPollChangedAsync(OrganizationId organizationId, ChannelMessageRecord message, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _pollChanges.Add((organizationId, message));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    /// <summary>Gets how the acts on platform polls that were told to their member ended.</summary>
    public IReadOnlyList<(OrganizationId Organization, MemberId Member, Guid ClientRequestId, ChannelPollActionKind Kind, ChannelPollActionStatus Outcome)> PollActionsFinished
    {
        get
        {
            lock (_gate)
            {
                return [.. _pollActionsFinished];
            }
        }
    }

    private readonly List<(OrganizationId Organization, MemberId Member, Guid ClientRequestId, ChannelPollActionKind Kind, ChannelPollActionStatus Outcome)> _pollActionsFinished = [];

    public Task PublishChannelPollActionFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid clientRequestId,
        ChannelPollActionKind kind,
        ChannelPollActionStatus outcome,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _pollActionsFinished.Add((organizationId, requestedByMemberId, clientRequestId, kind, outcome));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishChannelPollReadFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ChannelPollReadOutcome outcome,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _pollReadsFinished.Add((organizationId, requestedByMemberId, commandId, outcome));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    /// <summary>Waits until <paramref name="predicate"/> holds, re-evaluating after every publish; returns <see langword="false"/> on timeout.</summary>
    public async Task<bool> WaitForAsync(Func<RecordingOmnichannelRealtimeNotifier, bool> predicate, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        using CancellationTokenSource cts = new(timeout);
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                changed = _changed.Task;
            }

            if (predicate(this))
            {
                return true;
            }

            try
            {
                await changed.WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return predicate(this);
            }
        }
    }

    public Task PublishChannelOperationFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid channelAccountId,
        ChannelOperationOutcome outcome,
        CancellationToken ct)
        => Task.CompletedTask;

    public Task PublishAccountLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct)
        => Task.CompletedTask;

    public Task PublishChannelLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid conversationId,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct = default)
        => Task.CompletedTask;

    private void SignalChange()
    {
        TaskCompletionSource previous;
        lock (_gate)
        {
            previous = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        previous.SetResult();
    }

    private List<T> Snapshot<T>(List<T> source)
    {
        lock (_gate)
        {
            return [.. source];
        }
    }
}
