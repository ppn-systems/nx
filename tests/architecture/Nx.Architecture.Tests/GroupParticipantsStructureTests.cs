// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the read-only Zalo group participants list (prompt 333): derived data only, tenant scoped, never logged or persisted, no roster sweep.</summary>
public sealed partial class GroupParticipantsStructureTests
{
    private const BindingFlags AllMembers = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void NoMigrationAddsAParticipantsTable()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Migrations", "Scripts");
        string[] offenders =
        [
            .. Directory.EnumerateFiles(folder, "*.sql")
                .Where(static f => File.ReadAllLines(f).Any(static l =>
                    l.Contains("participant", StringComparison.OrdinalIgnoreCase)
                    && (l.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase) || l.Contains("ALTER TABLE", StringComparison.OrdinalIgnoreCase))))
                .Select(Path.GetFileName)!,
        ];

        Assert.True(offenders.Length == 0, "A participants table would be a second copy of personal data: " + string.Join(", ", offenders));
    }

    [Fact]
    public void ParticipantSql_IsOrganizationScoped_GroupOnly_AndSkipsErasedSenders()
    {
        Type owner = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly
            .GetType("Nx.Infrastructure.Persistence.Omnichannel.GroupParticipantSql", throwOnError: true)!;
        FieldInfo field = owner.GetField("ListByConversation", AllMembers) ?? throw new InvalidOperationException("ListByConversation not found.");
        string sql = (string)field.GetRawConstantValue()!;

        foreach (string required in new[] { "m.organization_id = $1", "c.organization_id = $1", "c.kind = 1", "m.sender_display_name IS NOT NULL", "m.direction = 1" })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ParticipantFiles_NeverLogOrPersist()
    {
        string[] files =
        [
            "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresGroupParticipantStore.cs",
            "server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs",
            "client/Nx.Socket/Session/SocketSession.GroupParticipants.cs",
            "app/Nx.Shell/Services/GroupParticipantSessionService.cs",
            "client/Nx.Socket/Abstractions/IGroupParticipantSocketClient.cs",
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
    public void GroupParticipantSessionService_IsStateless()
    {
        string text = Read("app/Nx.Shell/Services/GroupParticipantSessionService.cs");

        Assert.DoesNotContain("SocketWorkspaceSession", text, StringComparison.Ordinal);
        Assert.Empty(StaticFieldRegex().Matches(text));
        Assert.Equal(1, InstanceFieldRegex().Count(text));
        Assert.Contains("private readonly ISocketSession _socket;", text, StringComparison.Ordinal);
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

    [Fact]
    public void GetGroupParticipants_IsHandledOnlyByTheDedicatedHandler()
    {
        string[] handlers =
        [
            .. Sources("server/Nx.Handlers")
                .Where(static f => File.ReadAllText(f).Contains("OmnichannelOpCode.GetGroupParticipants)", StringComparison.Ordinal))
                .Select(RepositoryLayout.Relative),
        ];

        Assert.Equal(["server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs"], handlers);
    }

    [Fact]
    public void ClientPort_IsAbstractOnTheInterface()
    {
        string text = Read("ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs");

        Assert.Contains("IGroupParticipantClient? GroupParticipantClient { get; }", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GroupParticipantClient =>", text, StringComparison.Ordinal);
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

    [GeneratedRegex(@"\bstatic\s+(?!readonly\b)(?!class\b)(?!async\b)[\w<>\[\]?,. ]+\s+_?\w+\s*(=|;)")]
    private static partial Regex StaticFieldRegex();

    [GeneratedRegex(@"^\s*private\s+(readonly\s+)?(?!static\b)[\w<>\[\]?,.]+\s+_\w+\s*(=|;)", RegexOptions.Multiline)]
    private static partial Regex InstanceFieldRegex();
}
