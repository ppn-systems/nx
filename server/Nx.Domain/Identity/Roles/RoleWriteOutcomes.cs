// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Roles;

/// <summary>Result of creating or updating a custom role in the persistence layer.</summary>
/// <param name="CatalogChanged">The catalog is not the one the change was decided on; nothing was written.</param>
/// <param name="Saved">The stored role; <see langword="null"/> when nothing was written.</param>
public readonly record struct RoleUpsertOutcome(bool CatalogChanged, OrganizationRoleDefinition? Saved);

/// <summary>Result of deleting a custom role in the persistence layer.</summary>
/// <param name="CatalogChanged">The catalog is not the one the change was decided on; nothing was written.</param>
/// <param name="Holders">The members that held the role; <see langword="null"/> when nothing was deleted.</param>
public readonly record struct RoleDeleteOutcome(bool CatalogChanged, IReadOnlyList<MemberId>? Holders);
