// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Contacts;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Result of synchronizing the caller's personal conversation labels.
/// </summary>
public sealed record SyncConversationLabelsResult(OpStatus Status, IReadOnlyList<ConversationLabelRecord> Labels);
