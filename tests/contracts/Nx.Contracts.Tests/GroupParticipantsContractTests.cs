// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class GroupParticipantsContractTests
{
    [Fact]
    public void Opcodes_AreFreeAndPaired()
    {
        Assert.Equal(0x4080, OmnichannelOpCode.GetGroupParticipants);
        Assert.Equal(0x4081, OmnichannelOpCode.GetGroupParticipantsReply);
        Assert.Equal(0, OmnichannelOpCode.GetGroupParticipants % 2);
        Assert.Equal(1, OmnichannelOpCode.GetGroupParticipantsReply % 2);

        ushort[] values =
        [
            .. typeof(OmnichannelOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetRawConstantValue()!),
        ];

        Assert.Equal(1, values.Count(static v => v == 0x4080));
        Assert.Equal(1, values.Count(static v => v == 0x4081));
    }

    [Fact]
    public void Packets_UseTheirOpcodes()
    {
        Assert.Equal(0x4080, GetGroupParticipants.StaticOpCode);
        Assert.Equal(0x4081, GetGroupParticipantsReply.StaticOpCode);
    }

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
