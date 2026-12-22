// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Contracts.Tests;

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

    [Fact]
    public void RetiredOmnichannelPackets_StayRetired()
    {
        string[] retired =
        [
            "BulkMarkConversationsRead",
            "BulkMarkConversationsReadReply",
            "ReorderTags",
            "UpsertQuickReplyTopic",
            "UpsertQuickReplyTopicReply",
            "DeleteQuickReplyTopic",
            "TakeConversation",
            "RecallMessage",
            "SendTyping",
            "QuickReplyTopicWire",
            "ContactIdentityWire",
            "PostMessageReply",
        ];

        string[] offenders =
        [
            .. typeof(OmnichannelOpCode).Assembly.GetTypes()
                .Where(t => retired.Contains(t.Name, StringComparer.Ordinal))
                .Select(static t => t.FullName ?? t.Name),
        ];

        Assert.True(offenders.Length == 0, "Retired Omnichannel contract types came back: " + string.Join(", ", offenders));
    }

    [Fact]
    public void RemovedUnreadFields_StayRemoved()
    {
        List<string> offenders = [];
        Collect(offenders, "OpenRoomReply", ["Created", "MetadataVersion"]);
        Collect(offenders, "SyncRoomReply", ["HeadSeq"]);

        (string Type, string Member)[] dtoMembers =
        [
            ("RoomSummaryWire", "MetadataVersion"),
            ("RoomMemberWire", "JoinedAtUnixMs"),
            ("OrganizationRoleDefinitionWire", "AuthorityTier"),
            ("DataSubjectRequestWire", "SubjectContactId"),
            ("DataSubjectRequestWire", "RequestedBy"),
            ("DataSubjectRequestWire", "CompletedAtUnixMs"),
            ("DataSubjectRequestWire", "FailureCode"),
        ];
        foreach ((string typeName, string member) in dtoMembers)
        {
            Type dto = ContractReflection.GetWireDtos().Single(t => t.Name == typeName);
            if (dto.GetProperty(member, BindingFlags.Public | BindingFlags.Instance) is not null)
            {
                offenders.Add(typeName + "." + member);
            }
        }

        Assert.True(offenders.Count == 0, "Removed unread wire fields came back: " + string.Join(", ", offenders));
    }

    [Fact]
    public void SyncReplies_ExposeBooleanHasMore()
    {
        foreach (string typeName in new[] { "SyncRoomReply", "SyncConversationReply", "GetRoomHistoryReply" })
        {
            Type type = PacketTypes(".S2C").Single(t => t.Name == typeName);
            PropertyInfo? property = type.GetProperty("HasMore", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(property);
            Assert.Equal(typeof(bool), property.PropertyType);
        }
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
