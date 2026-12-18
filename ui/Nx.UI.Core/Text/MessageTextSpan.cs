// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Text;

/// <summary>
/// Contiguous segment of a tokenized chat message body.
/// </summary>
public readonly record struct MessageTextSpan(
    MessageTextSpanKind Kind,
    string Text,
    MessageTextStyle Style = MessageTextStyle.None);
