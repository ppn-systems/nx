// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.UI.Core.Omnichannel;

/// <summary>Receive status and load of one agent as shown by the client.</summary>
public sealed record AgentAvailabilityItem(Guid MemberId, AgentAvailability Availability, bool IsOnline, int Unreplied);
