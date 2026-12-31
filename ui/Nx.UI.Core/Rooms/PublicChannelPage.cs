// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Models;

/// <summary>One page of public groups; the rows are empty unless <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
public sealed record PublicChannelPage(OpStatus Status, IReadOnlyList<PublicChannelItem> Channels, bool HasMore);
