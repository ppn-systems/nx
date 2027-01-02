// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Seen-by projection for the caller's latest own message.</summary>
/// <param name="MessageId">The latest own message the projection applies to.</param>
/// <param name="SeenCount">Number of other members whose read position reached the message.</param>
/// <param name="Names">Up to <see cref="SeenByProjector.MaxInlineNames"/> reader names (small rooms only).</param>
/// <param name="IsAggregate">Whether the room is large (count only, shown in message details).</param>
public sealed record SeenByResult(Guid MessageId, int SeenCount, IReadOnlyList<string> Names, bool IsAggregate);

/// <summary>Pure projection of read positions onto the caller's latest own message.</summary>
public static class SeenByProjector
{
    /// <summary>Most reader names shown inline before the "+N" overflow.</summary>
    public const int MaxInlineNames = 3;

    /// <summary>
    /// Computes who has seen the caller's latest own message, or <see langword="null"/> when receipts are off or there is no such message.
    /// </summary>
    public static SeenByResult? Project(
        IReadOnlyList<ChatMessageItem> messages,
        RoomReadReceiptSummary summary,
        Func<Guid, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(nameOf);
        if (!summary.Enabled)
        {
            return null;
        }

        ChatMessageItem? latest = FindLatestOwn(messages);
        if (latest is null)
        {
            return null;
        }

        if (summary.IsAggregate)
        {
            return new SeenByResult(latest.MessageId, summary.AnonymousReadSeqs.Count(s => s >= latest.RoomSeq), [], true);
        }

        List<string> names = [];
        int seen = 0;
        foreach (KeyValuePair<Guid, long> reader in summary.MemberReadSeqs)
        {
            if (reader.Value < latest.RoomSeq)
            {
                continue;
            }

            seen++;
            if (nameOf(reader.Key) is { Length: > 0 } name)
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return new SeenByResult(latest.MessageId, seen, names, false);
    }

    /// <summary>Returns the caller's latest own message (not system, not an internal note), or <see langword="null"/> when there is none.</summary>
    public static ChatMessageItem? FindLatestOwn(IReadOnlyList<ChatMessageItem> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        for (int i = messages.Count - 1; i >= 0; i--)
        {
            ChatMessageItem candidate = messages[i];
            if (!candidate.IsSystem && !candidate.IsKept && candidate.IsMine && !candidate.IsInternalNote)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Returns <paramref name="messages"/> with the latest own message marked <see cref="MessageDeliveryState.Seen"/> when anyone saw it.</summary>
    public static IReadOnlyList<ChatMessageItem> ApplySeenState(IReadOnlyList<ChatMessageItem> messages, SeenByResult? result)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (result is null || result.IsAggregate || result.SeenCount == 0)
        {
            return messages;
        }

        List<ChatMessageItem> copy = [.. messages];
        int index = copy.FindIndex(m => m.MessageId == result.MessageId);
        if (index >= 0 && copy[index].DeliveryState == MessageDeliveryState.Sent)
        {
            copy[index] = copy[index] with { DeliveryState = MessageDeliveryState.Seen };
        }

        return copy;
    }

    /// <summary>
    /// Pill text for a group room ("Seen by A, B +N"); empty for direct rooms (they keep the plain "Seen" pill) and when nobody saw it.
    /// </summary>
    public static string FormatInlineLabel(SeenByResult? result, ConversationKind kind, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        if (result is null || result.IsAggregate || result.SeenCount == 0 || kind == ConversationKind.Direct)
        {
            return string.Empty;
        }

        if (result.Names.Count == 0)
        {
            return loc.Format(nameof(LocalizationService.SeenByCount), result.SeenCount);
        }

        IEnumerable<string> shown = result.Names.Take(MaxInlineNames);
        string joined = string.Join(", ", shown);
        int more = result.SeenCount - result.Names.Take(MaxInlineNames).Count();
        return more > 0 ? loc.Format(nameof(LocalizationService.SeenByMore), joined, more) : loc.Format(nameof(LocalizationService.SeenBy), joined);
    }
}
