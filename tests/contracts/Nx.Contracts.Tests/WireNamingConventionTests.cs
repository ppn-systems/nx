// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class WireNamingConventionTests
{
    // Generic frozen acknowledgement shared by every mutation (documented exception to the suffix rule).
    private static readonly string[] s_s2cExceptions = ["MutationResult"];

    // Only the two QuickReply requests remain allow-listed (they name the quick-reply feature, not a reply packet); prompt 127 renames them.
    private static readonly string[] s_c2sExceptions = ["DeleteQuickReply", "UpsertQuickReply"];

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
            .Where(static t => (t.Name.EndsWith("Reply", StringComparison.Ordinal)
                || t.Name.EndsWith("Event", StringComparison.Ordinal))
                && !s_c2sExceptions.Contains(t.Name))
            .Select(static t => t.FullName!)];

        Assert.True(offenders.Length == 0, "C2S packets must not end with Reply or Event: " + string.Join(", ", offenders));
    }

    [Fact]
    public void RemovedIdentityMembers_StayRemoved()
    {
        List<string> offenders = [];
        Collect(offenders, "RegisterPushDeviceReply", ["DeviceId"]);
        Collect(offenders, "UnregisterPushDevice", ["DeviceId"]);
        Collect(offenders, "AuthenticateSessionReply", ["Role", "Capabilities"]);
        Collect(offenders, "SignInWithPasswordReply", ["Role", "Capabilities"]);

        Assert.True(offenders.Count == 0, "Removed members came back: " + string.Join(", ", offenders));
    }

    [Fact]
    public void RemovedIdentityParallelArrays_StayRemoved()
    {
        List<string> offenders = [];
        Collect(offenders, "ProvisionMember", ["RoleSlugs", "RoleExpiresAtUnixMs"]);
        Collect(offenders, "SetMemberRoles", ["RoleSlugs", "RoleExpiresAtUnixMs"]);
        string[] principalFields = ["OrganizationId", "MemberId", "DeviceSessionId", "DisplayName", "RoleSlugs", "EffectivePermissions"];
        Collect(offenders, "AuthenticateSessionReply", principalFields);
        Collect(offenders, "SignInWithPasswordReply", principalFields);

        foreach (string dll in Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.Identity.dll"))
        {
            foreach (Type type in Assembly.LoadFrom(dll).GetTypes())
            {
                if (type.Name.Contains("CustomRole", StringComparison.Ordinal))
                {
                    offenders.Add(type.FullName ?? type.Name);
                }
            }
        }

        Assert.True(offenders.Count == 0, "Removed Identity wire members came back: " + string.Join(", ", offenders));
    }

    private static void Collect(List<string> offenders, string typeName, string[] forbidden)
    {
        Type type = PacketTypes(".C2S").Concat(PacketTypes(".S2C")).Single(t => t.Name == typeName);
        foreach (string member in forbidden)
        {
            if (type.GetProperty(member, BindingFlags.Public | BindingFlags.Instance) is not null)
            {
                offenders.Add(typeName + "." + member);
            }
        }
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
