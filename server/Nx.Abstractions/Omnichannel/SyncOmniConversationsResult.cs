// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of synchronizing the caller's conversation list.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Conversations">Recent conversations with the caller's read position.</param>
public readonly record struct SyncOmniConversationsResult(OpStatus Status, IReadOnlyList<OmniConversationSummary> Conversations);
