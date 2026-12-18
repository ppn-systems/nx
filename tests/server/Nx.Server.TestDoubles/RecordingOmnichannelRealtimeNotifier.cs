// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Server.TestDoubles;

/// <summary>Thread-safe <see cref="IOmnichannelRealtimeNotifier"/> that records every publish for assertions.</summary>
public sealed class RecordingOmnichannelRealtimeNotifier : IOmnichannelRealtimeNotifier
{
    private readonly System.Threading.Lock _gate = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(OrganizationId OrganizationId, OmniMessageRecord Message)> _messages = [];
    private readonly List<(OrganizationId OrganizationId, OmniConversationSummary Conversation)> _conversations = [];
    private readonly List<(OrganizationId OrganizationId, ChannelAccountRecord Account)> _accounts = [];
    private readonly List<(OrganizationId OrganizationId, MemberId RequestedBy, ZaloQrLoginUpdate Update)> _qrUpdates = [];
    private readonly List<(OrganizationId OrganizationId, Guid ChannelAccountId)> _routingSettings = [];
    private readonly List<(OrganizationId OrganizationId, OmniAgentAvailabilityRow Agent)> _availability = [];

    /// <summary>Gets the published messages.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, OmniMessageRecord Message)> Messages
        => this.Snapshot(_messages);

    /// <summary>Gets the published conversation changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, OmniConversationSummary Conversation)> Conversations
        => this.Snapshot(_conversations);

    /// <summary>Gets the published account status changes.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, ChannelAccountRecord Account)> Accounts
        => this.Snapshot(_accounts);

    /// <summary>Gets the published QR login updates.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, MemberId RequestedBy, ZaloQrLoginUpdate Update)> QrUpdates
        => this.Snapshot(_qrUpdates);

    public Task PublishOmniMessageAsync(OrganizationId organizationId, OmniMessageRecord message, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _messages.Add((organizationId, message));
        }

        this.SignalChange();

        return Task.CompletedTask;
    }

    public Task PublishOmniConversationChangedAsync(OrganizationId organizationId, OmniConversationSummary conversation, CancellationToken ct = default)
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
    public IReadOnlyList<(OrganizationId OrganizationId, OmniAgentAvailabilityRow Agent)> AvailabilityChanges
        => this.Snapshot(_availability);

    public Task PublishOmniRoutingSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _routingSettings.Add((organizationId, channelAccountId));
        }

        this.SignalChange();
        return Task.CompletedTask;
    }

    public Task PublishOmniAgentAvailabilityChangedAsync(OrganizationId organizationId, OmniAgentAvailabilityRow agent, CancellationToken ct = default)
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

    public Task PublishZaloQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        ZaloQrLoginUpdate update,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _qrUpdates.Add((organizationId, requestedByMemberId, update));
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
