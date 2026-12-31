// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Zalo groups: no roster sweep and no group administration (create, rename, members, roles).</summary>
public sealed class GroupParticipantsStructureTests
{
    [Fact]
    public void ZaloConnector_HasNoRosterSweepAndNoGroupAdministration()
    {
        string[] allowedProfile =
        [
            "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs",
            "satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs",
            "satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs",
        ];
        string[] forbidden =
        [
            "KickGroupMemberAsync", "PromoteGroupAdminAsync", "CreateGroupAsync", "LeaveGroupAsync", "DisperseGroupAsync",
            "ChangeGroupOwnerAsync", "JoinGroupViaLinkAsync", "GetPendingGroupMembersAsync", "GetGroupBlockedMembersAsync",
            "CreateGroup", "AddUserToGroup", "RemoveUserFromGroup", "ChangeGroupName", "DisperseGroup", "UpdateGroupSettings",
            "ChangeGroupOwner",
        ];

        string[] connectorFiles = Sources("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(connectorFiles);
        string[] profileUsers = [.. connectorFiles.Where(static f => File.ReadAllText(f).Contains("GetUserProfileAsync(", StringComparison.Ordinal)).Select(RepositoryLayout.Relative)];
        Assert.All(profileUsers, f => Assert.Contains(f, allowedProfile));

        foreach (string file in Sources("satellites"))
        {
            string text = File.ReadAllText(file);
            foreach (string call in forbidden)
            {
                Assert.False(text.Contains(call, StringComparison.Ordinal), $"{RepositoryLayout.Relative(file)} must not call {call}.");
            }
        }
    }

    private static string[] Sources(string folder)
    {
        string root = Path.Combine(RepositoryLayout.Root, folder.Replace('/', Path.DirectorySeparatorChar));
        string sep = Path.DirectorySeparatorChar.ToString();
        return
        [
            .. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "bin" + sep, StringComparison.Ordinal) && !f.Contains(sep + "obj" + sep, StringComparison.Ordinal)),
        ];
    }
}
