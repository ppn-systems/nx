// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Messages;

/// <summary>
/// Keyset cursor for message-search paging: the next page holds only hits strictly older than this row.
/// </summary>
/// <param name="CreatedAtUtc">Creation time of the last hit of the previous page.</param>
/// <param name="MessageId">Identifier of the last hit of the previous page.</param>
public readonly record struct MessageSearchCursor(DateTimeOffset CreatedAtUtc, Guid MessageId);
