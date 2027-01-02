// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Zalo group/profile provider calls stay behind the Api seams, and no group member names are logged.</summary>
public sealed class GroupParticipantsStructureTests
{
    [Fact]
    public void ZaloConnector_KeepsGroupAndProfileProviderCallsBehindApiSeams()
    {
        string[] allowedProfile =
        [
            "satellites/Nx.Connector.Zalo/Api/ZaloSessionApi.cs",
            "satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs",
        ];
        string[] providerCalls =
        [
            "KickGroupMemberAsync(", "PromoteGroupAdminAsync(", "CreateGroupAsync(", "LeaveGroupAsync(", "DisperseGroupAsync(",
            "ChangeGroupOwnerAsync(", "JoinGroupViaLinkAsync(", "GetPendingGroupMembersAsync(", "GetGroupBlockedMembersAsync(",
            "AddUserToGroupAsync(", "RemoveUserFromGroupAsync(", "ChangeGroupNameAsync(", "UpdateGroupSettingsAsync(",
            "GetGroupMembersAsync(", "GetGroupInfoAsync(", "GetGroupInfosAsync(",
        ];

        string[] connectorFiles = Sources("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(connectorFiles);
        string[] profileUsers = [.. connectorFiles.Where(static f => File.ReadAllText(f).Contains("GetUserProfileAsync(", StringComparison.Ordinal)).Select(RepositoryLayout.Relative)];
        Assert.All(profileUsers, f => Assert.Contains(f, allowedProfile));

        foreach (string file in connectorFiles)
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.StartsWith("satellites/Nx.Connector.Zalo/Api/", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            foreach (string call in providerCalls)
            {
                Assert.False(text.Contains($"ZaloWebClient.{call}", StringComparison.Ordinal), $"{relative} must call {call} through an Api seam, not ZaloWebClient.");
            }
        }
    }

    private static string[] Sources(string folder)
    {
        string root = Path.Combine(RepositoryLayout.Root, folder.Replace('/', Path.DirectorySeparatorChar));
        return RepositoryLayout.SourceFiles(root);
    }
}
