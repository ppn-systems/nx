// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Contacts;

/// <summary>What the client remembers about the name of one organization member.</summary>
/// <param name="MemberId">The member.</param>
/// <param name="DisplayName">The latest display name the client learnt; empty when erased.</param>
/// <param name="IsErased">The member's personal data was erased, so no name may be kept or shown.</param>
public sealed record MemberNameEntry(Guid MemberId, string DisplayName, bool IsErased);
