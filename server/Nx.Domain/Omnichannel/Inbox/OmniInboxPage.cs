// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>One page of an inbox query.</summary>
/// <param name="Rows">The conversation summaries of this page, in sort order.</param>
/// <param name="HasMore">Whether another page exists.</param>
public sealed record OmniInboxPage(IReadOnlyList<OmniConversationSummary> Rows, bool HasMore);
