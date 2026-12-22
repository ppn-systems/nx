// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the audit value of a contact merge.</summary>
public sealed class MergeContactsWireTests
{
    [Fact]
    public void AuditAction_ContactsMerged_Is27()
        => Assert.Equal((short)27, (short)AuditAction.ContactsMerged);
}
