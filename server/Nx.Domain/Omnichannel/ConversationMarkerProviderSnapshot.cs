// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel;

/// <summary>The marker lists read from the provider in one pull; <see langword="null"/> means that list was not fetched this pass.</summary>
/// <param name="PinnedThreadIds">Provider thread ids that are pinned.</param>
/// <param name="MutedUntilByThreadId">Mute end per provider thread id; forever is <see cref="ConversationMarkerPolicy.MuteForever"/>.</param>
/// <param name="UnreadThreadIds">Provider thread ids marked unread.</param>
public sealed record ConversationMarkerProviderSnapshot(
    IReadOnlySet<string>? PinnedThreadIds,
    IReadOnlyDictionary<string, DateTimeOffset>? MutedUntilByThreadId,
    IReadOnlySet<string>? UnreadThreadIds);
