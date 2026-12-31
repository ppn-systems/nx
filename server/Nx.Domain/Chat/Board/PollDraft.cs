// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Chat.Board;

/// <summary>A validated poll waiting to be written with its message.</summary>
/// <param name="Options">Trimmed option texts.</param>
/// <param name="Multiple">Whether a member may pick more than one option.</param>
/// <param name="Anonymous">Whether nobody can see who voted.</param>
/// <param name="ClosesAt">End time, or <see langword="null"/>.</param>
public sealed record PollDraft(IReadOnlyList<string> Options, bool Multiple, bool Anonymous, DateTimeOffset? ClosesAt);
