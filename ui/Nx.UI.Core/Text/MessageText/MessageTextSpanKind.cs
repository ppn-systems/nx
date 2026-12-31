// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Semantic kind of a tokenized segment inside a chat message body.
/// </summary>
public enum MessageTextSpanKind : byte
{
    /// <summary>Standard message prose.</summary>
    Plain = 0,

    /// <summary>Highlighted <c>@mention</c> token.</summary>
    Mention = 1,

    /// <summary>Highlighted HTTP/HTTPS URL or email address.</summary>
    Link = 2,
}
