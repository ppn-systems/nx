// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat.Polls.C2S;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Deals.C2S;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.Contracts.Tests;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>
/// Convention gate: every bounded array a client can put on a C2S packet is either guarded by a <see cref="ComposerLimits"/>
/// constant that equals the contract bound, or listed with a reason why no client guard exists. <c>C2SBoundsTests</c> proves the
/// wire is bounded; this proves the client never builds a packet the server would reject with <c>MALFORMED_PACKET</c>.
/// </summary>
public sealed class ClientGuardCoverageTests
{
    private static readonly string[] s_sourceRoots = ["app", "ui"];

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
        [$"{nameof(CreatePoll)}.{nameof(CreatePoll.MaxOptions)}"] = nameof(ComposerLimits.MaxPollOptions),
        [$"{nameof(GetPolls)}.{nameof(GetPolls.MaxMessageIds)}"] = nameof(ComposerLimits.MaxPollsPerRead),
        [$"{nameof(SendMessage)}.{nameof(SendMessage.MaxMentionIds)}"] = nameof(ComposerLimits.MaxMentions),
        ["CreateChannelPoll.MaxOptions"] = nameof(ComposerLimits.MaxPollOptions),
        [$"{nameof(SendChannelMessage)}.{nameof(SendChannelMessage.MaxMentions)}"] = nameof(ComposerLimits.MaxChannelMentions),
        [$"{nameof(AddRoomMembers)}.{nameof(AddRoomMembers.MaxMemberIds)}"] = nameof(ComposerLimits.MaxMembersPerRequest),
        [$"{nameof(CreateChannel)}.{nameof(CreateChannel.MaxInitialMemberIds)}"] = nameof(ComposerLimits.MaxMembersPerRequest),
        [$"{nameof(SetRoomConversationLabels)}.{nameof(SetRoomConversationLabels.MaxLabelIds)}"] = nameof(ComposerLimits.MaxLabelsPerRoom),
        [$"{nameof(UpsertConversationLabel)}.{nameof(UpsertConversationLabel.MaxRoomIds)}"] = nameof(ComposerLimits.MaxRoomsPerLabel),
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxConversationIds)}"] = nameof(ComposerLimits.MaxBulkConversations),
        [$"{nameof(MergeContacts)}.{nameof(MergeContacts.MaxSourceContactIds)}"] = nameof(ComposerLimits.MaxMergeSources),
        [$"{nameof(SetConversationAssignees)}.{nameof(SetConversationAssignees.MaxAssigneeMemberIds)}"] = nameof(ComposerLimits.MaxAssignees),
        [$"{nameof(SetConversationTags)}.{nameof(SetConversationTags.MaxTagIds)}"] = nameof(ComposerLimits.MaxTagsPerConversation),
        ["ListInboxConversations.MaxTagIds"] = nameof(ComposerLimits.MaxInboxTags),
    };

    /// <summary>
    /// Mapped bounds that a session service guards with the contract constant itself: the services do not use the view models.
    /// </summary>
    private static readonly HashSet<string> s_guardedByTheBound = new(StringComparer.Ordinal)
    {
        $"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxConversationIds)}",
        $"{nameof(SetConversationTags)}.{nameof(SetConversationTags.MaxTagIds)}",
    };

    /// <summary>Contract bounds with no client guard, each with the reason.</summary>
    private static readonly Dictionary<string, string> s_exempt = new(StringComparer.Ordinal)
    {
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxAddTagIds)}"] = "callers always pass one tag id (TagSessionService bulk tag)",
        [$"{nameof(BulkTagConversations)}.{nameof(BulkTagConversations.MaxRemoveTagIds)}"] = "callers always pass one tag id (TagSessionService bulk tag)",
        ["VoteChannelPoll.MaxPositions"] = "the card sends one position for each ticked option of the poll it shows, and the server stores at most 50 options",
        ["ListInboxConversations.MaxChannelAccountIds"] = "no account is sent; the filter bar reads every account",
        ["GetInboxCounts.MaxChannelAccountIds"] = "no account is sent; the filter bar reads every account",
        ["ListCustomerBook.MaxTagIds"] = "no screen sends it yet; prompts 704 and 705 build the filter of the book of customers, add the client limit and remove this entry",
        ["ListCustomerBook.MaxChannelAccountIds"] = "no screen sends it yet; prompts 704 and 705 build the filter of the book of customers, add the client limit and remove this entry",
        ["DeleteLibraryFiles.MaxObjectIds"] = "only the Blazor portal is to send it, from the page of the file library (prompt 802), in batches of at most that many; not guarded by ComposerLimits",
        ["RequestLibraryLinks.MaxObjectIds"] = "only the Blazor portal sends it, from the page of the file library (prompt 801), in batches of that many; not guarded by ComposerLimits",
        ["GiveSignIn.MaxRoleGrants"] = "only the Blazor portal sends it; not guarded by ComposerLimits",
        ["ImportCustomers.MaxLines"] = "only the Blazor portal sends it, in packets of that many; not guarded by ComposerLimits",
        ["ExportCustomers.MaxTagIds"] = "only the Blazor portal sends it, with the filters of its table; not guarded by ComposerLimits",
        ["ExportCustomers.MaxChannelAccountIds"] = "only the Blazor portal sends it, with the filters of its table; not guarded by ComposerLimits",
        ["ListAuditLog.MaxActions"] = "only the Blazor portal sends it, with a question it builds of a handful of actions; not guarded by ComposerLimits",
        ["ListPeople.MaxAccountIds"] = "only the Blazor portal sends it, in packets of at most that many; not guarded by ComposerLimits",
        ["AddAdministeredRoomMembers.MaxMemberIds"] = "the Blazor portal adds one person at a time",
        ["GetMemberPictures.MaxMemberIds"] = "only the Blazor portal sends it, for the circles on its screen, and keeps within it; not guarded by ComposerLimits",
        [$"{nameof(SetOrganizationUnitMembers)}.{nameof(SetOrganizationUnitMembers.MaxAddMemberIds)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(SetOrganizationUnitMembers)}.{nameof(SetOrganizationUnitMembers.MaxRemoveMemberIds)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(ProvisionMember)}.{nameof(ProvisionMember.MaxRoleGrants)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(SetMemberRoles)}.{nameof(SetMemberRoles.MaxRoleGrants)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(SetMemberRoles)}.{nameof(SetMemberRoles.MaxBaseGrants)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(UpsertOrganizationRole)}.{nameof(UpsertOrganizationRole.MaxInherits)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        [$"{nameof(UpsertOrganizationRole)}.{nameof(UpsertOrganizationRole.MaxPermissions)}"] = "guarded in the Blazor portal, not by ComposerLimits",
        ["RoutingSettingsWire.MaxAgents"] = "guarded in the omnichannel settings view models, not by ComposerLimits",
        ["QuickReplyWire.MaxAttachmentObjectIds"] = "guarded in the omnichannel settings view models, not by ComposerLimits",
        [$"{nameof(ReorderDealStages)}.{nameof(ReorderDealStages.MaxStageIds)}"] = "the app and the portal keep at most eight active steps in a pipeline; not guarded by ComposerLimits",
        ["ReorderDealPipelines.MaxPipelineIds"] = "the app orders only the member's own pipelines, at most five, and the portal keeps within the server's own limit; not guarded by ComposerLimits",
        ["UpsertDealPipeline.MaxMemberIds"] = "the app sends no list of members; not guarded by ComposerLimits",
        ["RunChannelAccountOperation.MaxItems"] = "only the Blazor portal sends it; not guarded by ComposerLimits",
        ["RunChannelWorkspaceOperation.MaxItems"] = "sent from ChannelToolsDialogViewModel, not the message composer; not guarded by ComposerLimits",
    };

    [Fact]
    public void EveryC2SArrayBound_HasClientLimit_OrIsExempt()
    {
        List<string> missing = FindUncovered(FindArrayBounds(C2SRoots()).Keys);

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
        List<string> missing = FindUncovered(FindArrayBounds([typeof(CanaryArrayPacket)]).Keys);

        Assert.Equal([$"{nameof(CanaryArrayPacket)}.{nameof(CanaryArrayPacket.MaxIds)}"], missing);
    }

    [Fact]
    public void EveryManifestArrayBound_IsMappedOrExempt()
    {
        // The golden manifest is the source of truth for bounded fields, so a bound the reflection scan cannot see still fails here.
        string manifest = RepositoryFiles.PathOf("tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt");
        List<string> keys = [];
        foreach (string line in File.ReadAllLines(manifest))
        {
            string[] parts = line.Split(" | ");
            if (parts.Length > 1 && parts[1] is "array" or "items")
            {
                string[] path = parts[0].Split('.');
                keys.Add($"{path[^2]}.Max{path[^1]}");
            }
        }

        Assert.NotEmpty(keys);
        List<string> missing = FindUncovered(keys);
        Assert.True(missing.Count == 0, "Manifest array bounds without a client guard or exemption: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryMappedClientLimit_IsReferencedByProductionCode()
    {
        string[] sources = [.. s_sourceRoots
            .SelectMany(dir => Directory.EnumerateFiles(RepositoryFiles.PathOf(dir), "*.cs", SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && Path.GetFileName(f) != "ComposerLimits.cs")
            .Select(File.ReadAllText)];

        foreach ((string bound, string limit) in s_clientLimits)
        {
            string guard = s_guardedByTheBound.Contains(bound) ? bound : $"ComposerLimits.{limit}";
            Assert.True(
                sources.Any(src => src.Contains(guard, StringComparison.Ordinal)),
                $"{bound} is mapped but no production code in app/ or ui/ references {guard}; the guard is missing.");
        }
    }

    private static List<string> FindUncovered(IEnumerable<string> bounds)
        => [.. bounds.Where(static k => !s_clientLimits.ContainsKey(k) && !s_exempt.ContainsKey(k)).Distinct().Order(StringComparer.Ordinal)];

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
    private abstract class CanaryArrayPacket
    {
        public const int MaxIds = 7;

        public Guid[] Ids { get; set; } = [];
    }
}
