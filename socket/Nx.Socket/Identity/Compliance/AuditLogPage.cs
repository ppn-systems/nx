// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Identity.Compliance;

/// <summary>A page of the audit log.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Entries">The entries, newest first.</param>
/// <param name="HasMore">Whether more follow in the direction asked.</param>
/// <param name="Total">How many entries match the filter, whatever the cursor.</param>
public sealed record AuditLogPage(OpStatus Status, IReadOnlyList<AuditEntrySnapshot> Entries, bool HasMore, PagedTotal Total);
