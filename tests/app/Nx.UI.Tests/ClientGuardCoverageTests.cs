// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Omnichannel.C2S;
using Nx.UI.ViewModels.Composer;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>
/// Convention gate: every bounded array a client can put on a C2S packet is either guarded by a <see cref="ComposerLimits"/>
/// constant that equals the contract bound, or listed with a reason why no client guard exists. <c>C2SBoundsTests</c> proves the
/// wire is bounded; this proves the client never builds a packet the server would reject with <c>MALFORMED_PACKET</c>.
/// </summary>
public sealed class ClientGuardCoverageTests
{
    private static readonly string[] s_contractAssemblies =
    [
        "Nx.Contracts.Common",
        "Nx.Contracts.Identity",
        "Nx.Contracts.Chat",
        "Nx.Contracts.Omnichannel",
        "Nx.Contracts.Storage",
    ];

    /// <summary>Contract bound ("Type.MaxProperty") to the <see cref="ComposerLimits"/> constant the client guards with.</summary>
    private static readonly Dictionary<string, string> s_clientLimits = new(StringComparer.Ordinal)
    {
        [$"{nameof(SendMessage)}.{nameof(SendMessage.MaxMentionIds)}"] = nameof(ComposerLimits.MaxMentions),
        [$"{nameof(AddRoomMembers)}.{nameof(AddRoomMembers.MaxMemberIds)}"] = nameof(ComposerLimits.MaxMembersPerRequest),
        [$"{nameof(CreateChannel)}.{nameof(CreateChannel.MaxInitialMemberIds)}"] = nameof(ComposerLimits.MaxMembersPerRequest),
        [$"{nameof(SetRoomConversationLabels)}.{nameof(SetRoomConversationLabels.MaxLabelIds)}"] = nameof(ComposerLimits.MaxLabelsPerRoom),
        [$"{nameof(UpsertConversationLabel)}.{nameof(UpsertConversationLabel.MaxRoomIds)}"] = nameof(ComposerLimits.MaxRoomsPerLabel),
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxConversationIds)}"] = nameof(ComposerLimits.MaxBulkConversations),
        [$"{nameof(MergeContacts)}.{nameof(MergeContacts.MaxSourceContactIds)}"] = nameof(ComposerLimits.MaxMergeSources),
        [$"{nameof(SetConversationAssignees)}.{nameof(SetConversationAssignees.MaxAssigneeMemberIds)}"] = nameof(ComposerLimits.MaxAssignees),
        [$"{nameof(SetConversationTags)}.{nameof(SetConversationTags.MaxTagIds)}"] = nameof(ComposerLimits.MaxTagsPerConversation),
    };

    /// <summary>Contract bounds with no client guard, each with the reason.</summary>
    private static readonly Dictionary<string, string> s_exempt = new(StringComparer.Ordinal)
    {
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxAddTagIds)}"] = "callers always pass one tag id (TagSessionService bulk tag)",
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxRemoveTagIds)}"] = "callers always pass one tag id (TagSessionService bulk tag)",
        [$"{nameof(BulkMarkConversationsRead)}.{nameof(BulkMarkConversationsRead.MaxConversationIds)}"] = "no client caller on master; add a ComposerLimits constant with the first caller",
        [$"{nameof(ReorderTags)}.{nameof(ReorderTags.MaxTagIds)}"] = "no client caller on master; add a ComposerLimits constant with the first caller",
        [$"{nameof(SetOrganizationUnitMembers)}.{nameof(SetOrganizationUnitMembers.MaxMemberIds)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(ProvisionMember)}.{nameof(ProvisionMember.MaxRoleGrants)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(SetMemberRoles)}.{nameof(SetMemberRoles.MaxRoleGrants)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(UpsertOrganizationRole)}.{nameof(UpsertOrganizationRole.MaxInherits)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(UpsertOrganizationRole)}.{nameof(UpsertOrganizationRole.MaxPermissions)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        ["RoutingSettingsWire.MaxAgents"] = "guarded in the omnichannel settings view models, not by ComposerLimits",
        ["RoutingSettingsWire.MaxWorkingDays"] = "guarded in the omnichannel settings view models, not by ComposerLimits",
        ["QuickReplyWire.MaxAttachmentObjectIds"] = "guarded in the omnichannel settings view models, not by ComposerLimits",
    };

    [Fact]
    public void EveryC2SArrayBound_HasClientLimit_OrIsExempt()
    {
        List<string> missing = [.. FindArrayBounds(C2SRoots()).Keys.Where(static k => !s_clientLimits.ContainsKey(k) && !s_exempt.ContainsKey(k)).Order(StringComparer.Ordinal)];

        Assert.True(
            missing.Count == 0,
            "Bounded C2S arrays without a client guard: " + string.Join(", ", missing)
            + ". Add a ComposerLimits constant and guard the caller, or add an exemption with a reason.");
    }

    [Fact]
    public void ClientLimits_EqualTheContractBounds()
    {
        Dictionary<string, FieldInfo> bounds = FindArrayBounds(C2SRoots());
        foreach ((string bound, string limitName) in s_clientLimits)
        {
            Assert.True(bounds.TryGetValue(bound, out FieldInfo? contract), $"{bound} is not a C2S array bound.");
            FieldInfo? limit = typeof(ComposerLimits).GetField(limitName, BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(limit);
            Assert.Equal((int)contract!.GetRawConstantValue()!, (int)limit.GetRawConstantValue()!);
        }
    }

    [Fact]
    public void ExemptionList_HasNoStaleEntries()
    {
        Dictionary<string, FieldInfo> bounds = FindArrayBounds(C2SRoots());
        foreach (string key in s_exempt.Keys)
        {
            Assert.True(bounds.ContainsKey(key), $"Exemption {key} no longer names a bound; remove it.");
            Assert.False(s_clientLimits.ContainsKey(key), $"{key} is both guarded and exempt; remove the exemption.");
        }
    }

    [Fact]
    public void CanaryUnmappedArrayBound_WouldFail()
    {
        Dictionary<string, FieldInfo> bounds = FindArrayBounds([typeof(CanaryArrayPacket)]);

        string key = $"{nameof(CanaryArrayPacket)}.{nameof(CanaryArrayPacket.MaxIds)}";
        Assert.Contains(key, bounds.Keys);
        Assert.False(s_clientLimits.ContainsKey(key) || s_exempt.ContainsKey(key));
    }

    private static List<Type> C2SRoots()
        => [.. s_contractAssemblies
            .Select(static name => Assembly.Load(name))
            .SelectMany(static a => a.GetTypes())
            .Where(static t => t.IsClass && t.IsPublic && t.Namespace is not null && t.Namespace.Contains(".C2S", StringComparison.Ordinal))];

    /// <summary>Every public <c>const int Max&lt;Property&gt;</c> whose property is an array, on the roots and the owned DTOs reachable from them.</summary>
    private static Dictionary<string, FieldInfo> FindArrayBounds(IEnumerable<Type> roots)
    {
        Dictionary<string, FieldInfo> found = new(StringComparer.Ordinal);
        HashSet<Type> seen = [];
        Queue<Type> queue = new(roots);
        while (queue.Count > 0)
        {
            Type type = queue.Dequeue();
            if (!seen.Add(type))
            {
                continue;
            }

            foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                Type propType = prop.PropertyType;
                if (propType.IsArray && propType != typeof(byte[]))
                {
                    FieldInfo? constant = type.GetField($"Max{prop.Name}", BindingFlags.Public | BindingFlags.Static);
                    if (constant is { IsLiteral: true } && constant.FieldType == typeof(int))
                    {
                        found[$"{type.Name}.{constant.Name}"] = constant;
                    }
                }

                Type target = propType.IsArray ? propType.GetElementType()! : propType;
                if (target.IsClass && target != typeof(string) && target.Namespace is { } ns && ns.StartsWith("Nx.Contracts.", StringComparison.Ordinal))
                {
                    queue.Enqueue(target);
                }
            }
        }

        return found;
    }

    /// <summary>Stands in for a future packet outside a <c>.C2S</c> namespace with an array and its bound.</summary>
    private sealed class CanaryArrayPacket
    {
        public const int MaxIds = 7;

        public Guid[] Ids { get; set; } = [];
    }
}
