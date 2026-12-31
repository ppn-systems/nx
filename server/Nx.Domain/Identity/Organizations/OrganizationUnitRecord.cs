// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Organizations;

/// <summary>Domain representation of an organization unit and the managed room that mirrors it.</summary>
/// <param name="OrganizationId">Owning organization.</param>
/// <param name="UnitId">Unit identifier.</param>
/// <param name="Kind">Unit kind (immutable).</param>
/// <param name="Name">Unit display name; also the managed room name.</param>
/// <param name="RoomId">Managed private channel identifier.</param>
/// <param name="MemberCount">Number of assigned members.</param>
public sealed record OrganizationUnitRecord(
    OrganizationId OrganizationId,
    Guid UnitId,
    OrganizationUnitKind Kind,
    string Name,
    RoomId RoomId,
    int MemberCount);
