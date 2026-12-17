// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Inline quote-reply reference rendered inside a message bubble and above the composer.
/// </summary>
public sealed record QuoteReplyPreview(Guid TargetMessageId, string AuthorName, string Snippet);
