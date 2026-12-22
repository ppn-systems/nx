// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// The only data the portal persists about a signed-in administrator (<c>nx.admin.session</c>).
/// The password, the permission list and everything else are never stored.
/// </summary>
/// <param name="Token">Opaque device session token; rotates on every restore.</param>
/// <param name="OrganizationSlug">Organization the session belongs to.</param>
/// <param name="MemberId">Signed-in member identifier.</param>
/// <param name="DisplayName">Display name shown in the layout.</param>
/// <param name="Persistent">True when stored in <c>localStorage</c>; false for <c>sessionStorage</c> (not serialized).</param>
public sealed record VaultEntry(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("organizationSlug")] string OrganizationSlug,
    [property: JsonPropertyName("memberId")] string MemberId,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonIgnore] bool Persistent = true);
