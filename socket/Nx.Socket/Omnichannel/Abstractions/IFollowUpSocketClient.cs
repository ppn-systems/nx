// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Follow-ups: the next task of an agent about a customer.</summary>
public interface IFollowUpSocketClient
{
    /// <summary>Reads the open follow-up of a contact and the latest finished ones.</summary>
    Task<GetFollowUpsOutcome> GetFollowUpsAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Sets the follow-up of the customer of a conversation, replacing the open one.</summary>
    Task<FollowUpOutcome> SetFollowUpAsync(Guid conversationId, FollowUpDraft draft, CancellationToken ct = default);

    /// <summary>Sets the follow-up of a customer named alone, as one without a conversation, replacing the open one.</summary>
    Task<FollowUpOutcome> SetContactFollowUpAsync(Guid contactId, FollowUpDraft draft, CancellationToken ct = default);

    /// <summary>Finishes a follow-up and, when <paramref name="nextFollowUp"/> is given, sets the next one in the same step.</summary>
    Task<FollowUpOutcome> FinishFollowUpAsync(Guid followUpId, int version, FollowUpDraft? nextFollowUp, CancellationToken ct = default);

    /// <summary>Cancels an open follow-up.</summary>
    Task<OpStatus> CancelFollowUpAsync(Guid followUpId, int version, CancellationToken ct = default);

    /// <summary>Subscribes to changes of the open follow-up of contacts.</summary>
    IDisposable SubscribeFollowUpChanged(Action<FollowUpChange> callback);

    /// <summary>Subscribes to the caller's follow-ups becoming due.</summary>
    IDisposable SubscribeFollowUpDue(Action<FollowUpSnapshot> callback);
}
