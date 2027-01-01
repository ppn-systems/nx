// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Members;

namespace Nx.Abstractions.Identity.Members;

/// <summary>One page of a member search; <see cref="Next"/> is null on the last page.</summary>
public sealed record MemberSearchOutcome(OpStatus Status, IReadOnlyList<MemberRecord> Members, MemberSearchCursor? Next);
