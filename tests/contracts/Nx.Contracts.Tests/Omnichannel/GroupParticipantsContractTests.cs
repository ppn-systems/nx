// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel.Conversations;
using Xunit;

namespace Nx.Contracts.Tests.Omnichannel;

public sealed class GroupParticipantsContractTests
{
    [Fact]
    public void GroupParticipantWire_CarriesNoPhoneOrAvatarField()
    {
        string[] names =
        [
            .. typeof(GroupParticipantWire)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(static p => p.Name)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["DisplayName", "LastMessageAtUnixMs", "ProviderUserId"], names);
    }
}
