// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;

namespace Nx.Shell.Services.Composer;

/// <summary>
/// A colleague's looked-up name is never written inside a quote of an internal room, or an erasure could not take it
/// back. The row shown names the quote from the quoted message.
/// </summary>
internal static class StoredQuote
{
    internal static QuoteReplyPreview? Neutral(QuoteReplyPreview? quote, string author)
        => quote is null ? null : quote with { AuthorName = author };
}
