// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OrganizationChatSettingsContractTests
{
    [Fact]
    public void AuditAction_ChatReceipts_Values_Are42And43()
    {
        Assert.Equal(42, (int)AuditAction.ChatReceiptsEnabled);
        Assert.Equal(43, (int)AuditAction.ChatReceiptsDisabled);
    }
}
