// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

public sealed class WireNamingConventionTests
{
    // Generic frozen acknowledgement shared by every mutation (documented exception to the suffix rule).
    private static readonly string[] s_s2cExceptions = ["MutationResult"];

    [Fact]
    public void S2C_PacketNames_EndWithReplyOrEvent()
    {
        string[] offenders = [.. PacketTypes(".S2C")
            .Where(static t => !t.Name.EndsWith("Reply", StringComparison.Ordinal)
                && !t.Name.EndsWith("Event", StringComparison.Ordinal)
                && !s_s2cExceptions.Contains(t.Name))
            .Select(static t => t.FullName!)];

        Assert.True(offenders.Length == 0, "S2C packets must end with Reply or Event: " + string.Join(", ", offenders));
    }

    [Fact]
    public void C2S_PacketNames_DoNotEndWithReplyOrEvent()
    {
        string[] offenders = [.. PacketTypes(".C2S")
            .Where(static t => t.Name.EndsWith("Reply", StringComparison.Ordinal)
                || t.Name.EndsWith("Event", StringComparison.Ordinal))
            .Select(static t => t.FullName!)];

        Assert.True(offenders.Length == 0, "C2S packets must not end with Reply or Event: " + string.Join(", ", offenders));
    }

    [Fact]
    public void RetiredChatWireMemberNames_StayRetired()
    {
        string[] retired = ["SenderId", "AuthorId", "Limited"];
        List<string> offenders = [];
        foreach (Type type in ContractReflection.GetPackets().Concat(ContractReflection.GetWireDtos()))
        {
            foreach (string name in retired)
            {
                if (type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is not null)
                {
                    offenders.Add(type.Name + "." + name);
                }
            }
        }

        Assert.True(offenders.Count == 0, "Retired wire member names came back: " + string.Join(", ", offenders));
    }

    private static IEnumerable<Type> PacketTypes(string namespaceSuffix)
    {
        foreach (string dll in Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll"))
        {
            Assembly assembly = Assembly.LoadFrom(dll);
            foreach (Type type in assembly.GetTypes())
            {
                if (type.IsClass
                    && !type.IsAbstract
                    && typeof(IPacket).IsAssignableFrom(type)
                    && type.Namespace is not null
                    && type.Namespace.EndsWith(namespaceSuffix, StringComparison.Ordinal))
                {
                    yield return type;
                }
            }
        }
    }
}
