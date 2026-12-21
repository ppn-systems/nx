// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel;

/// <summary>
/// Pure reconcile rules of the provider pull: turns the provider's pin, mute and manual-unread lists into changes of the local
/// markers. A local change that is pending or newer than the read always wins. An empty provider list never clears a local
/// marker, because the provider client returns an empty list when it cannot parse an answer; the last marker cleared in the
/// provider app therefore converges on the next Nx edit (a follow-up may confirm an empty result on two consecutive passes).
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
                PlanPin(state, provider.PinnedThreadIds, changes);
            }

            if (!state.MutePending)
            {
                PlanMute(state, provider.MutedUntilByThreadId, now, changes);
            }

            if (!state.ManualUnreadPending)
            {
                PlanUnread(state, provider.UnreadThreadIds, changes);
            }
        }

        return changes.Count == 0 ? Array.Empty<ConversationMarkerPulledChange>() : changes;
    }

    private static void PlanPin(ConversationMarkerLocalState state, IReadOnlySet<string>? pinned, List<ConversationMarkerPulledChange> changes)
    {
        if (pinned is null)
        {
            return;
        }

        bool desired = pinned.Contains(state.ProviderThreadId);
        if (desired == state.Pinned || (!desired && pinned.Count == 0))
        {
            return;
        }

        changes.Add(new ConversationMarkerPulledChange(state.ConversationId, ConversationMarkerChange.Pin(desired)));
    }

    private static void PlanUnread(ConversationMarkerLocalState state, IReadOnlySet<string>? unread, List<ConversationMarkerPulledChange> changes)
    {
        if (unread is null)
        {
            return;
        }

        bool desired = unread.Contains(state.ProviderThreadId);
        if (desired == state.ManualUnread || (!desired && unread.Count == 0))
        {
            return;
        }

        changes.Add(new ConversationMarkerPulledChange(state.ConversationId, ConversationMarkerChange.ManualUnread(desired)));
    }

    private static void PlanMute(
        ConversationMarkerLocalState state,
        IReadOnlyDictionary<string, DateTimeOffset>? muted,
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

        if (localActive && muted.Count > 0)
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
