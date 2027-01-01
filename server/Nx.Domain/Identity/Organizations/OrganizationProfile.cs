// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Organizations;

/// <summary>What every member of an organization sees about it.</summary>
/// <param name="Name">Display name.</param>
/// <param name="LogoObjectId">Logo storage object, or <see langword="null"/> when there is none.</param>
public sealed record OrganizationProfile(string Name, StorageObjectId? LogoObjectId);
