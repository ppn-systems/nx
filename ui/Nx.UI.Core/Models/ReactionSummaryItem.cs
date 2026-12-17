// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Aggregated emoji reaction pill attached to a message.
/// </summary>
public sealed record ReactionSummaryItem(string Emoji, int Count, bool ReactedByMe);
