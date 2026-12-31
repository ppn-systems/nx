// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>The stored provider row used as the pivot of an older-history fetch.</summary>
/// <param name="ProviderMessageId">Provider message identifier of the row.</param>
/// <param name="CreatedAt">Provider timestamp of the row.</param>
public readonly record struct ProviderMessageAnchor(string ProviderMessageId, DateTimeOffset CreatedAt);
