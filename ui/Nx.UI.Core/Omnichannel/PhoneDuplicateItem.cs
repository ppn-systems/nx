// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;

namespace Nx.UI.Core.Omnichannel;

/// <summary>Another customer with the same phone number, and the newest of its conversations the member may see.</summary>
public sealed record PhoneDuplicateItem(Guid ContactId, string Name, Guid RoomId, Guid ChannelAccountId, ChannelKind Channel);
