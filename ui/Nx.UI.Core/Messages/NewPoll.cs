// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Messages;

/// <summary>What a new poll is created from.</summary>
/// <param name="Question">The question.</param>
/// <param name="Options">Option texts.</param>
/// <param name="Multiple">Whether a member may pick more than one.</param>
/// <param name="Anonymous">Whether nobody can see who voted.</param>
/// <param name="ClosesAtUtc">End time, or <see langword="null"/>.</param>
public sealed record NewPoll(string Question, IReadOnlyList<string> Options, bool Multiple, bool Anonymous, DateTimeOffset? ClosesAtUtc);
