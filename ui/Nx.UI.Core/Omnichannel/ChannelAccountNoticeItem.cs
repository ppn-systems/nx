// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Omnichannel;

/// <summary>
/// A channel account that needs attention from a manager. Carries no state name and no reason.
/// </summary>
public sealed record ChannelAccountNoticeItem(string DisplayName);
