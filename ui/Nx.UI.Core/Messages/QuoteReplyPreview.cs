// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Messages;

/// <summary>
/// Inline quote-reply reference rendered inside a message bubble and above the composer.
/// </summary>
public sealed record QuoteReplyPreview(Guid TargetMessageId, string AuthorName, string Snippet);
