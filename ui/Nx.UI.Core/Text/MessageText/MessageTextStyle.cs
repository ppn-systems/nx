// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Inline formatting flags applied to a <see cref="MessageTextSpan"/>.
/// </summary>
[Flags]
public enum MessageTextStyle : byte
{
    /// <summary>No inline styling.</summary>
    None = 0,

    /// <summary>Bold emphasis (<c>**text**</c>).</summary>
    Bold = 1,

    /// <summary>Italic emphasis (<c>*text*</c>).</summary>
    Italic = 2,

    /// <summary>Underlined text (<c>__text__</c>).</summary>
    Underline = 4,

    /// <summary>Strikethrough text (<c>~~text~~</c>).</summary>
    Strikethrough = 8,

    /// <summary>Monospace inline code (<c>`code`</c>).</summary>
    Code = 16,
}
