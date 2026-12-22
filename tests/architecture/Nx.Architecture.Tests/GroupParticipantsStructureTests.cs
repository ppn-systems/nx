// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards the privacy rules of Zalo group participants: names never logged or persisted, no roster sweep, no group administration.</summary>
public sealed class GroupParticipantsStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void ParticipantFiles_NeverLogOrPersist()
    {
        string[] files =
        [
            "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresGroupParticipantStore.cs",
            "server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs",
            "socket/Nx.Socket/Omnichannel/GroupParticipantSocketClient.cs",
            "app/Nx.Shell/Services/Omnichannel/GroupParticipantSessionService.cs",
            "socket/Nx.Socket/Abstractions/IGroupParticipantSocketClient.cs",
            "ui/Nx.UI.Core/Abstractions/IGroupParticipantClient.cs",
        ];

        foreach (string file in files)
        {
            string text = Read(file);
            foreach (string forbidden in new[] { "ILogger", "LoggerMessage", "Console.", "Debug.", "Trace.", "File.", "LocalStore", "Preferences", "Storage" })
            {
                Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{file} must not contain '{forbidden}'.");
            }
        }
    }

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
