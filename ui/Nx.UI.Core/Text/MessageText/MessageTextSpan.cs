// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Contiguous segment of a tokenized chat message body.
/// </summary>
public readonly record struct MessageTextSpan(
    MessageTextSpanKind Kind,
    string Text,
    MessageTextStyle Style = MessageTextStyle.None);
