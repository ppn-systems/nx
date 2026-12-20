// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that room and membership are read in one statement through the shared guard and nowhere inline.</summary>
public sealed class RoomAccessSingleLookupStructureTests
{
    private static readonly string[] s_inlineLookupAllowList =
    [
        "RoomMembershipService.cs",
        "RoomInvitationService.cs",
        "RoomModerationService.cs",
    ];

    [Fact]
    public void IRoomAccessStore_DeclaresOnlyGetRoomWithMembership()
    {
        MethodInfo[] methods = typeof(IRoomAccessStore).GetMethods();

        MethodInfo method = Assert.Single(methods);
        Assert.Equal("GetRoomWithMembershipAsync", method.Name);
        Assert.Equal(typeof(Task<RoomWithMembership?>), method.ReturnType);
        Assert.Null(typeof(IRoomStore).GetMethod("GetRoomWithMembershipAsync"));
    }

    [Fact]
    public void RoomMessagingService_UsesOnlyTheNarrowAccessPort()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", "RoomMessagingService.cs"));

        Assert.Contains("IRoomAccessStore roomAccessStore", source, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "IRoomStore", "GetRoomAsync(", "GetRoomMemberAsync(", "ChatStoreAppendStatus.Appended => OpStatus.Ok", "ChatStoreAppendStatus.Duplicate => OpStatus.Ok" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CallerRoomAccessGuard_DependsOnTheNarrowAccessPort()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", "CallerRoomAccessGuard.cs"));

        Assert.Contains("IRoomAccessStore roomAccessStore", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IRoomStore", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ChatSql_GetRoomWithMembership_IsOneTenantScopedJoin()
    {
        string sql = Constant(File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat", "ChatSql.cs")), "GetRoomWithMembership");

        Assert.True(Count(sql, "organization_id = $1") >= 2, "both inner selects must keep organization_id = $1");
        Assert.Contains("LEFT JOIN", sql, StringComparison.Ordinal);
        Assert.Contains("room_member", sql, StringComparison.Ordinal);
        int open = sql.IndexOf("\"\"\"", StringComparison.Ordinal);
        int close = sql.LastIndexOf("\"\"\"", StringComparison.Ordinal);
        string statement = sql[(open + 3)..close].Trim();
        Assert.EndsWith(";", statement, StringComparison.Ordinal);
        Assert.DoesNotContain(';', statement[..^1]);
    }

    [Fact]
    public void PostgresRoomAccessStore_GetRoomWithMembership_IsOneDeferredStatement()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat", "PostgresRoomAccessStore.cs"));
        int start = source.IndexOf("Task<RoomWithMembership?> GetRoomWithMembershipAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int next = source.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        string body = next < 0 ? source[start..] : source[start..next];

        Assert.Contains("OpenDeferredAsync", body, StringComparison.Ordinal);
        Assert.Contains("CreateFirstCommand(ChatSql.GetRoomWithMembership)", body, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "foreach", "for (", ".OpenAsync(" })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CallerRoomAccessGuard_DoesNotRunTwoLookups()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", "CallerRoomAccessGuard.cs"));

        Assert.DoesNotContain("GetRoomAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomMemberAsync(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OtherChatServices_DoNotCallTheTwoLookupsInline()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat");
        string[] files =
        [
            .. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
        ];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            if (s_inlineLookupAllowList.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.False(text.Contains("GetRoomAsync(", StringComparison.Ordinal), $"{file} calls GetRoomAsync inline");
            Assert.False(text.Contains("GetRoomMemberAsync(", StringComparison.Ordinal), $"{file} calls GetRoomMemberAsync inline");
        }
    }

    [Fact]
    public void RoomPreferenceService_HasNoRoomStoreAndNoInlineAccessLookups()
    {
        Type type = typeof(Nx.Application.Chat.RoomPreferenceService);
        foreach (ConstructorInfo constructor in type.GetConstructors())
        {
            Assert.DoesNotContain(constructor.GetParameters(), p => p.ParameterType == typeof(IRoomStore));
        }

        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", "RoomPreferenceService.cs"));
        Assert.Contains("RequireRoomActorAsync", source, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "GetRoomAsync(", "GetRoomMemberAsync(", "IRoomStore" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AllowListedServices_OnlyCallTheirLegitimateInlineLookup()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat");

        Assert.DoesNotContain("GetRoomMemberAsync(", File.ReadAllText(Path.Combine(root, "RoomMembershipService.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomAsync(", File.ReadAllText(Path.Combine(root, "RoomInvitationService.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomAsync(", File.ReadAllText(Path.Combine(root, "RoomModerationService.cs")), StringComparison.Ordinal);
    }

    private static string Constant(string source, string name)
    {
        int start = source.IndexOf("string " + name + " =", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} not found");
        int end = source.IndexOf("\"\"\";", source.IndexOf("\"\"\"", start, StringComparison.Ordinal) + 3, StringComparison.Ordinal);
        Assert.True(end > start);
        return source[start..(end + 4)];
    }

    private static int Count(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
