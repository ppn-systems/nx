// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Abstractions.Persistence;

/// <summary>The place in the member order a search page ended: folded name, then id.</summary>
public readonly record struct MemberSearchCursor(string SortName, MemberId MemberId);

/// <summary>A member found by a search, with the folded name the order uses.</summary>
public sealed record MemberSearchRow(MemberRecord Member, string SortName);
