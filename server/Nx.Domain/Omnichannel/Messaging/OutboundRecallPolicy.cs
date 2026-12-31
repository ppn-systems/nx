// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Outcome of the agent-recall decision for one stored message.</summary>
public enum RecallDecision
{
    /// <summary>The recall may be sent to the provider.</summary>
    Allowed,

    /// <summary>The message is already recalled; nothing to do.</summary>
    AlreadyRecalled,

    /// <summary>The channel has no recall (for example Messenger).</summary>
    ChannelUnsupported,

    /// <summary>The message was not sent by an agent through Nx (customer message, note, or typed on the phone).</summary>
    NotRecallable,

    /// <summary>The caller neither sent the message nor may assign.</summary>
    NotAuthorised,

    /// <summary>The message was not delivered or lacks the provider ids a recall needs.</summary>
    NotDelivered,

    /// <summary>The message is older than the Nx pre-check window.</summary>
    WindowExpired,
}

/// <summary>Facts about a stored message that decide whether an agent may recall it.</summary>
/// <param name="Direction">Message direction.</param>
/// <param name="SenderMemberId">Agent that sent it through Nx; <see langword="null"/> when not sent through Nx.</param>
/// <param name="DeliveryState">Provider delivery state.</param>
/// <param name="HasProviderIds">Whether both provider ids are stored.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="RecalledAt">Recall time, when already recalled.</param>
public readonly record struct RecallSubject(
    MessageDirection Direction,
    Guid? SenderMemberId,
    DeliveryState DeliveryState,
    bool HasProviderIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RecalledAt);

/// <summary>Pure rules deciding whether an agent may recall an outbound message for both sides.</summary>
public static class OutboundRecallPolicy
{
    /// <summary>Decides whether the caller may recall the message; the first matching rule wins.</summary>
    /// <param name="subject">Facts about the stored message.</param>
    /// <param name="capabilities">What the conversation's channel can do; its recall capability decides support and window.</param>
    /// <param name="callerMemberId">The calling member.</param>
    /// <param name="callerCanAssign">Whether the caller holds the supervisor-style assign permission.</param>
    /// <param name="nowUtc">Current time.</param>
    /// <returns>The decision.</returns>
    public static RecallDecision Decide(RecallSubject subject, ChannelCapabilities capabilities, Guid callerMemberId, bool callerCanAssign, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        if (capabilities.Recall is not RecallCapability recall)
        {
            return RecallDecision.ChannelUnsupported;
        }

        if (subject.Direction != MessageDirection.Outbound || subject.SenderMemberId is null)
        {
            return RecallDecision.NotRecallable;
        }

        if (subject.RecalledAt is not null)
        {
            return RecallDecision.AlreadyRecalled;
        }

        if (subject.SenderMemberId != callerMemberId && !callerCanAssign)
        {
            return RecallDecision.NotAuthorised;
        }

        if (subject.DeliveryState != DeliveryState.Sent || !subject.HasProviderIds)
        {
            return RecallDecision.NotDelivered;
        }

        return nowUtc - subject.CreatedAt > recall.Window ? RecallDecision.WindowExpired : RecallDecision.Allowed;
    }
}
