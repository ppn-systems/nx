// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Fixtures;

/// <summary>Deterministic checks of <see cref="LogPrivacy"/>.</summary>
public sealed class LogPrivacyTests
{
    [Fact]
    public void ContainsDigitRun_AllDigitGuid_IsFalse()
    {
        const string text = "OrganizationId=00000000-0000-7000-8000-123456789012, ConversationId=00000000-0000-7000-8000-000000000000, Stage=route.";
        Assert.False(LogPrivacy.ContainsDigitRun(text, minimumLength: 9));
    }

    [Fact]
    public void ContainsDigitRun_NineDigitRunInsideTheLastGroupOfARandomLookingGuid_IsFalse()
    {
        const string text = "OrganizationId=0197aaaa-5bd9-75f2-b46c-21a942998787, Stage=publish.";
        Assert.False(LogPrivacy.ContainsDigitRun(text, minimumLength: 9));
    }

    [Fact]
    public void ContainsDigitRun_UpperCaseAndNFormGuid_IsFalse()
    {
        Assert.False(LogPrivacy.ContainsDigitRun("00000000-0000-7000-8000-123456789012".ToUpperInvariant(), minimumLength: 9));
        Assert.False(LogPrivacy.ContainsDigitRun("00000000000070008000123456789012", minimumLength: 9));
    }

    [Fact]
    public void ContainsDigitRun_PhoneNextToAGuid_IsTrue()
    {
        Assert.True(LogPrivacy.ContainsDigitRun("Stage=route 0900000123 OrganizationId=00000000-0000-7000-8000-123456789012", minimumLength: 9));
        Assert.False(LogPrivacy.ContainsDigitRun("call +84 900 000 123", minimumLength: 9));
        Assert.True(LogPrivacy.ContainsDigitRun(LogPrivacy.DigitsOnly("call +84 900 000 123"), minimumLength: 9));
    }

    [Fact]
    public void ContainsDigitRun_DigitsAroundARemovedGuid_DoNotJoin()
        => Assert.False(LogPrivacy.ContainsDigitRun("1234 00000000-0000-7000-8000-123456789012 5678", minimumLength: 8));

    [Fact]
    public void StripIdentifiers_NullText_Throws()
        => Assert.Throws<ArgumentNullException>(() => LogPrivacy.StripIdentifiers(null!));
}
