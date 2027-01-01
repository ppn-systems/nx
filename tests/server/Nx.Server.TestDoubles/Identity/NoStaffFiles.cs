// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identity.Audit;

namespace Nx.Server.TestDoubles.Identity;

/// <summary>For an erasure of a member who has no staff file: any call is a failure of the test.</summary>
public static class NoStaffFiles
{
    /// <summary>Fails: no file was expected to be deleted.</summary>
    public static AuditLogEntry Deleted(Guid recordId, Guid fileId)
        => throw new InvalidOperationException("No staff file was expected.");
}
