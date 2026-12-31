// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>A permission a copied role did not take over.</summary>
/// <param name="Node">The permission.</param>
/// <param name="ReasonKey">Resource key of why it was left out.</param>
public sealed record OmittedGrant(string Node, string ReasonKey);
