// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

public sealed class ContactDomainPolicyTests
{
    [Fact]
    public void TryNormalizeRequestMetadata_TrimsBothFields()
    {
        bool ok = ContactDomainPolicy.TryNormalizeRequestMetadata("  hi  ", " chat ", out string greeting, out string source);

        Assert.True(ok);
        Assert.Equal("hi", greeting);
        Assert.Equal("chat", source);
    }

    [Fact]
    public void TryNormalizeRequestMetadata_Nulls_BecomeEmpty()
    {
        bool ok = ContactDomainPolicy.TryNormalizeRequestMetadata(null, null, out string greeting, out string source);

        Assert.True(ok);
        Assert.Equal(string.Empty, greeting);
        Assert.Equal(string.Empty, source);
    }

    [Fact]
    public void TryNormalizeRequestMetadata_Greeting300Chars_IsAccepted()
    {
        string greeting = "  " + new string('a', 300) + "        ";

        Assert.True(ContactDomainPolicy.TryNormalizeRequestMetadata(greeting, null, out string normalized, out _));
        Assert.Equal(300, normalized.Length);
    }

    [Fact]
    public void TryNormalizeRequestMetadata_Greeting301Chars_IsRejected()
        => Assert.False(ContactDomainPolicy.TryNormalizeRequestMetadata(new string('a', 301), null, out _, out _));

    [Fact]
    public void TryNormalizeRequestMetadata_Source80Chars_IsAccepted()
        => Assert.True(ContactDomainPolicy.TryNormalizeRequestMetadata(null, new string('s', 80), out _, out string source) && source.Length == 80);

    [Fact]
    public void TryNormalizeRequestMetadata_Source81Chars_IsRejected()
        => Assert.False(ContactDomainPolicy.TryNormalizeRequestMetadata(null, new string('s', 81), out _, out _));

    [Fact]
    public void IsValidPeer_EmptyPeer_IsFalse()
        => Assert.False(ContactDomainPolicy.IsValidPeer(MemberId.NewVersion7(), default));

    [Fact]
    public void IsValidPeer_Self_IsFalse()
    {
        MemberId caller = MemberId.NewVersion7();

        Assert.False(ContactDomainPolicy.IsValidPeer(caller, caller));
    }

    [Fact]
    public void IsValidPeer_OtherMember_IsTrue()
        => Assert.True(ContactDomainPolicy.IsValidPeer(MemberId.NewVersion7(), MemberId.NewVersion7()));
}
