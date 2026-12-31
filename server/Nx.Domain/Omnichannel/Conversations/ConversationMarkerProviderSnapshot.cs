// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>The marker lists read from the provider in one pull; <see langword="null"/> means that list was not fetched this pass.</summary>
/// <param name="PinnedThreadIds">Provider thread ids that are pinned.</param>
/// <param name="MutedUntilByThreadId">Mute end per provider thread id; forever is <see cref="ConversationMarkerPolicy.MuteForever"/>.</param>
/// <param name="UnreadThreadIds">Provider thread ids marked unread.</param>
/// <param name="PinnedEmptyConfirmed">The pinned list was empty on two consecutive successful reads, so an empty list may clear local pins.</param>
/// <param name="MutedEmptyConfirmed">The muted list was empty on two consecutive successful reads, so an empty list may clear local mutes.</param>
/// <param name="UnreadEmptyConfirmed">The unread list was empty on two consecutive successful reads, so an empty list may clear local manual-unread marks.</param>
public sealed record ConversationMarkerProviderSnapshot(
    IReadOnlySet<string>? PinnedThreadIds,
    IReadOnlyDictionary<string, DateTimeOffset>? MutedUntilByThreadId,
    IReadOnlySet<string>? UnreadThreadIds,
    bool PinnedEmptyConfirmed = false,
    bool MutedEmptyConfirmed = false,
    bool UnreadEmptyConfirmed = false);
