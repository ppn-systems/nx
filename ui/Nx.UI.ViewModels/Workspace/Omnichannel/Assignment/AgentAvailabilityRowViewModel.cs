// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;

/// <summary>Immutable team row: one agent's receive status and load.</summary>
public sealed class AgentAvailabilityRowViewModel
{
    /// <summary>Creates a row.</summary>
    public AgentAvailabilityRowViewModel(Guid memberId, string displayName, AgentAvailability availability, bool isOnline, int unreplied, bool isSelf)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName ?? string.Empty;
        this.Availability = availability;
        this.IsOnline = isOnline;
        this.Unreplied = unreplied;
        this.IsSelf = isSelf;
    }

    /// <summary>Gets the agent member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Gets the display name; empty when unknown.</summary>
    public string DisplayName { get; }

    /// <summary>Gets the receive status.</summary>
    public AgentAvailability Availability { get; }

    /// <summary>Gets a value indicating whether the agent is online (separate from the receive status).</summary>
    public bool IsOnline { get; }

    /// <summary>Gets the number of assigned conversations awaiting a reply.</summary>
    public int Unreplied { get; }

    /// <summary>Gets a value indicating whether this row is the signed-in member.</summary>
    public bool IsSelf { get; }

    /// <summary>Gets a value indicating whether the status is Available.</summary>
    public bool IsAvailable => this.Availability == AgentAvailability.Available;

    /// <summary>Gets a value indicating whether the status is Away.</summary>
    public bool IsAway => this.Availability == AgentAvailability.Away;

    /// <summary>Gets a value indicating whether the status is Locked.</summary>
    public bool IsLocked => this.Availability == AgentAvailability.Locked;

    /// <summary>Gets a value indicating whether a display name is known.</summary>
    public bool HasName => this.DisplayName.Length > 0;
}
