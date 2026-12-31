// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Contacts;

public sealed class ContactDomainPolicyTests
{
    private static readonly MemberId s_caller = MemberId.NewVersion7();

    // The expected greeting is null where the input is rejected.
    public static TheoryData<string?, string?, string?, string> RequestMetadata()
        => new()
        {
            { "  hi  ", " chat ", "hi", "chat" },
            { null, null, string.Empty, string.Empty },
            { "  " + new string('a', 300) + "        ", null, new string('a', 300), string.Empty },
            { new string('a', 301), null, null, string.Empty },
            { null, new string('s', 80), string.Empty, new string('s', 80) },
            { null, new string('s', 81), null, string.Empty },
        };

    [Theory]
    [MemberData(nameof(RequestMetadata))]
    public void TryNormalizeRequestMetadata_TrimsAndBoundsBothFields(string? greeting, string? source, string? expectedGreeting, string expectedSource)
    {
        bool ok = ContactDomainPolicy.TryNormalizeRequestMetadata(greeting, source, out string normalized, out string normalizedSource);

        Assert.Equal(expectedGreeting is not null, ok);
        if (ok)
        {
            Assert.Equal((expectedGreeting, expectedSource), (normalized, normalizedSource));
        }
    }

    [Theory]
    [InlineData("nobody", false)]
    [InlineData("caller", false)]
    [InlineData("other", true)]
    public void IsValidPeer_IsAnotherMember(string who, bool expected)
    {
        MemberId peer = who switch
        {
            "caller" => s_caller,
            "other" => MemberId.NewVersion7(),
            _ => default,
        };

        Assert.Equal(expected, ContactDomainPolicy.IsValidPeer(s_caller, peer));
    }
}
