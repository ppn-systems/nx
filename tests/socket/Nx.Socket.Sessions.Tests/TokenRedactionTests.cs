// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class TokenRedactionTests
{
    [Fact]
    public void VaultEntryAndAuthReply_ToString_NeverContainTheToken()
    {
        const string Secret = "secret-token-value";

        string entry = TestData.Entry(Secret).ToString();
        string reply = TestData.Reply(Secret).ToString();

        Assert.DoesNotContain(Secret, entry, System.StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, reply, System.StringComparison.Ordinal);
        Assert.Contains(TestData.MemberId.ToString(), entry, System.StringComparison.Ordinal);
        Assert.Contains(TestData.MemberId.ToString(), reply, System.StringComparison.Ordinal);
    }
}
