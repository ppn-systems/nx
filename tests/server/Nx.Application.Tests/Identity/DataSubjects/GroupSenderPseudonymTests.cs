// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Application.Identity.DataSubjects;
using Nx.Domain.Identity.DataSubjects;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class GroupSenderPseudonymTests
{
    [Fact]
    public void Create_StartsWithPrefix_AndIs32LowercaseHexCharacters()
    {
        string token = GroupSenderPseudonym.Create();

        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, token, StringComparison.Ordinal);
        string hex = token[GroupSenderPolicy.ErasedPrefix.Length..];
        Assert.Equal(32, hex.Length);
        Assert.All(hex, static c => Assert.True(c is (>= '0' and <= '9') or (>= 'a' and <= 'f'), "lowercase hex"));
    }

    [Fact]
    public void Create_IsRandomPerCall_SoTwoErasuresOfTheSameIdYieldDifferentTokens()
    {
        // The token is derived from nothing: there is no (organization, id) input at all, so it cannot be recomputed from an id.
        HashSet<string> seen = [];
        for (int i = 0; i < 64; i++)
        {
            Assert.True(seen.Add(GroupSenderPseudonym.Create()));
        }
    }

    [Fact]
    public void Create_TakesNoInput_AndNeverContainsAnyProviderId()
    {
        Assert.Empty(typeof(GroupSenderPseudonym).GetMethod(nameof(GroupSenderPseudonym.Create))!.GetParameters());

        foreach (string providerId in new[] { "90123456789", "erased-sender" })
        {
            for (int i = 0; i < 16; i++)
            {
                string tail = GroupSenderPseudonym.Create()[GroupSenderPolicy.ErasedPrefix.Length..];
                Assert.DoesNotContain(providerId, tail, StringComparison.Ordinal);
            }
        }

        Assert.Equal("erased-sender:", GroupSenderPolicy.ErasedPrefix);
    }
}
