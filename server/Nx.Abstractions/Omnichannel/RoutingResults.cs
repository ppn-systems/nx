// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of reading routing settings together with the agent pool.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Settings">The settings (defaults when none were saved).</param>
/// <param name="Agents">The routing pool.</param>
public sealed record RoutingSettingsResult(OpStatus Status, RoutingSettings Settings, IReadOnlyList<RoutingAgent> Agents);

/// <summary>One row of the agent availability list.</summary>
/// <param name="MemberId">Agent member.</param>
/// <param name="Availability">Receive status.</param>
/// <param name="IsOnline">Whether the agent has a live connection.</param>
/// <param name="OpenAssigned">Open conversations assigned to the member; informational, not used by routing.</param>
/// <param name="Unreplied">Conversations assigned to the member whose latest customer message has not been answered (<c>waiting_since</c> set).</param>
public readonly record struct AgentAvailabilityRow(Guid MemberId, AgentAvailability Availability, bool IsOnline, int OpenAssigned, int Unreplied);

/// <summary>Result of listing agent availability.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Agents">Availability rows.</param>
public sealed record AgentAvailabilityResult(OpStatus Status, IReadOnlyList<AgentAvailabilityRow> Agents);

/// <summary>Command to replace the routing settings and pool of a channel account.</summary>
/// <param name="Settings">New settings (version is ignored; the store increments it).</param>
/// <param name="Agents">New pool.</param>
/// <param name="ApplyNewWeightsNow">Restart the cycle with the new weights immediately.</param>
public sealed record SetRoutingSettingsCommand(RoutingSettings Settings, IReadOnlyList<RoutingAgent> Agents, bool ApplyNewWeightsNow);
