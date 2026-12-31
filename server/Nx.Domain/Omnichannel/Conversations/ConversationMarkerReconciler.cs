// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Capabilities;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>
/// Pure reconcile rules of the provider pull: turns the provider's pin, mute and manual-unread lists into changes of the local
/// markers. A local change that is pending or newer than the read always wins. An empty provider list clears a local marker only
/// when the caller confirmed it on two consecutive successful reads (the per-kind <c>...EmptyConfirmed</c> flags of the snapshot),
/// because the provider client returns an empty list when it cannot parse an answer. The reconciler stays pure: it keeps no state.
/// </summary>
public static class ConversationMarkerReconciler
{
    /// <summary>Plans the local changes.</summary>
    /// <param name="local">The local states and the database read time.</param>
    /// <param name="provider">The provider lists.</param>
    /// <param name="capabilities">The capability row of the channel.</param>
    /// <param name="now">Current UTC time.</param>
    /// <returns>The changes ordered by conversation id, then kind.</returns>
    public static IReadOnlyList<ConversationMarkerPulledChange> Plan(
        ConversationMarkerLocalSnapshot local,
        ConversationMarkerProviderSnapshot provider,
        ChannelCapabilities capabilities,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(capabilities);

        List<ConversationMarkerPulledChange> changes = [];
        foreach (ConversationMarkerLocalState state in local.States.OrderBy(static s => s.ConversationId))
        {
            if (!ConversationMarkerPolicy.AcceptsConversation(state.ConversationKind, capabilities))
            {
                continue;
            }

            // Rule 2: a marker row written after the read is newer than the provider answer.
            if (state.UpdatedAt is DateTimeOffset updatedAt && updatedAt > local.ReadAt)
            {
                continue;
            }

            if (!state.PinPending)
            {
                PlanPin(state, provider.PinnedThreadIds, provider.PinnedEmptyConfirmed, changes);
            }

            if (!state.MutePending)
            {
                PlanMute(state, provider.MutedUntilByThreadId, provider.MutedEmptyConfirmed, now, changes);
            }

            if (!state.ManualUnreadPending)
            {
                PlanUnread(state, provider.UnreadThreadIds, provider.UnreadEmptyConfirmed, changes);
            }
        }

        return changes.Count == 0 ? Array.Empty<ConversationMarkerPulledChange>() : changes;
    }

    private static void PlanPin(ConversationMarkerLocalState state, IReadOnlySet<string>? pinned, bool confirmedEmpty, List<ConversationMarkerPulledChange> changes)
    {
        if (pinned is null)
        {
            return;
        }

        bool desired = pinned.Contains(state.ProviderThreadId);
        if (desired == state.Pinned || (!desired && pinned.Count == 0 && !confirmedEmpty))
        {
            return;
        }

        changes.Add(new ConversationMarkerPulledChange(state.ConversationId, ConversationMarkerChange.Pin(desired)));
    }

    private static void PlanUnread(ConversationMarkerLocalState state, IReadOnlySet<string>? unread, bool confirmedEmpty, List<ConversationMarkerPulledChange> changes)
    {
        if (unread is null)
        {
            return;
        }

        bool desired = unread.Contains(state.ProviderThreadId);
        if (desired == state.ManualUnread || (!desired && unread.Count == 0 && !confirmedEmpty))
        {
            return;
        }

        changes.Add(new ConversationMarkerPulledChange(state.ConversationId, ConversationMarkerChange.ManualUnread(desired)));
    }

    private static void PlanMute(
        ConversationMarkerLocalState state,
        IReadOnlyDictionary<string, DateTimeOffset>? muted,
        bool confirmedEmpty,
        DateTimeOffset now,
        List<ConversationMarkerPulledChange> changes)
    {
        if (muted is null)
        {
            return;
        }

        bool localActive = state.MutedUntil is DateTimeOffset localEnd && localEnd > now;
        if (muted.TryGetValue(state.ProviderThreadId, out DateTimeOffset providerEnd))
        {
            if (localActive && SameMute(state.MutedUntil!.Value, providerEnd))
            {
                return;
            }

            changes.Add(new ConversationMarkerPulledChange(
                state.ConversationId,
                providerEnd >= ConversationMarkerPolicy.MuteForever ? ConversationMarkerChange.MuteForever() : ConversationMarkerChange.Mute(providerEnd)));
            return;
        }

        if (localActive && (muted.Count > 0 || confirmedEmpty))
        {
            changes.Add(new ConversationMarkerPulledChange(state.ConversationId, ConversationMarkerChange.Unmute()));
        }
    }

    private static bool SameMute(DateTimeOffset local, DateTimeOffset provider)
    {
        if (local >= ConversationMarkerPolicy.MuteForever || provider >= ConversationMarkerPolicy.MuteForever)
        {
            return local >= ConversationMarkerPolicy.MuteForever && provider >= ConversationMarkerPolicy.MuteForever;
        }

        return (local - provider).Duration() <= ConversationMarkerPolicy.MuteMatchTolerance;
    }
}
