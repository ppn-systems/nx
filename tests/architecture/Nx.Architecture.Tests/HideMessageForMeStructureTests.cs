// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the per-member "delete for me" hide (no line counts).</summary>
public sealed partial class HideMessageForMeStructureTests
{
    private static readonly string[] s_filteredReads =
    [
        "SyncRoomDelta",
        "GetNewestRoomMessages",
        "GetRoomHistoryBefore",
        "SearchRoomMessages",
        "SearchMessagesAllRooms",
    ];

    // Member-scoped reads of message rows that deliberately do not apply the hide (see prompt 264 "Out of scope").
    private static readonly Dictionary<string, string> s_allowlist = new(StringComparer.Ordinal)
    {
        ["SyncRooms"] = "room-list last-message preview and unread/mention counts are out of scope for the hide",
        ["LockMessageForReaction"] = "row lock for a reaction write; returns no message content to the caller",
    };

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static Dictionary<string, string> ChatSqlConstants()
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat");
        foreach (string file in Directory.GetFiles(folder, "ChatSql*.cs"))
        {
            foreach (Match m in ConstPattern().Matches(File.ReadAllText(file)))
            {
                result[m.Groups[1].Value] = m.Groups[2].Value;
            }
        }

        return result;
    }

    private static string AttributeBlock(string source, string handlerName)
    {
        int handler = source.IndexOf(" " + handlerName + "(", StringComparison.Ordinal);
        Assert.True(handler >= 0, handlerName + " not found");
        int begin = source.LastIndexOf("/// <summary>", handler, StringComparison.Ordinal);
        return string.Join("\n", source[begin..handler].Split('\n')
            .Select(static l => l.Trim())
            .Where(static l => l.StartsWith("[Packet", StringComparison.Ordinal) || l.StartsWith("[RequirePermission", StringComparison.Ordinal))
            .Where(static l => !l.StartsWith("[PacketOpcode", StringComparison.Ordinal) && !l.StartsWith("[PacketRateLimit", StringComparison.Ordinal)));
    }

    [GeneratedRegex("""internal const string (\w+) = \$?\"\"\"(.*?)\"\"\";""", RegexOptions.Singleline)]
    private static partial Regex ConstPattern();

    [Fact]
    public void FiveMemberReads_FilterHiddenMessages_AndOverseeReadsDoNot()
    {
        Dictionary<string, string> sql = ChatSqlConstants();

        foreach (string name in s_filteredReads)
        {
            Assert.True(sql.ContainsKey(name), name + " not found");
            Assert.Contains("message_hidden", sql[name], StringComparison.Ordinal);
        }

        foreach (KeyValuePair<string, string> oversee in sql.Where(static kv => kv.Key.Contains("Oversee", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain("message_hidden", oversee.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NewMemberScopedMessageReads_MustFilterOrBeAllowlisted()
    {
        List<string> violations = [];
        foreach ((string name, string text) in ChatSqlConstants())
        {
            bool readsMessages = text.Contains("FROM message", StringComparison.Ordinal) || text.Contains("JOIN message", StringComparison.Ordinal);
            bool memberScoped = text.Contains("cleared_before_seq", StringComparison.Ordinal) && !text.Contains("UPDATE room_member", StringComparison.Ordinal);
            if (readsMessages && memberScoped
                && !text.Contains("message_hidden", StringComparison.Ordinal)
                && !s_allowlist.ContainsKey(name))
            {
                violations.Add(name);
            }
        }

        Assert.True(violations.Count == 0, "Member-scoped message reads without message_hidden or an allowlist reason: " + string.Join(", ", violations));
    }

    [Fact]
    public void Migration_ScopesByOrganization_WithForcedRowLevelSecurity()
    {
        string sql = Read("server", "Nx.Infrastructure", "Migrations", "Scripts", "0022_message_hidden.sql");

        Assert.Contains("organization_id", sql, StringComparison.Ordinal);
        Assert.Contains("FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE POLICY", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Handler_HasTheSameGateAsClearRoomHistory_ExceptTheRateLimit()
    {
        string source = Read("server", "Nx.Handlers", "Chat", "ChatManagementHandlers.cs");

        string hide = AttributeBlock(source, "HandleHideMessageForMeAsync");

        Assert.Contains("[RequirePermission(", hide, StringComparison.Ordinal);
        Assert.Equal(AttributeBlock(source, "HandleClearRoomHistoryAsync"), hide);
    }

    [Fact]
    public void ViewModel_CallsTheServerBeforeRemovingLocally()
    {
        string source = Read("ui", "Nx.UI.ViewModels", "Workspace", "WorkspaceViewModel.Timeline.cs");
        int start = source.IndexOf("private void DeleteMessageForMeCore(", StringComparison.Ordinal);
        int end = source.IndexOf("private void OpenShareMessageModalCore(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string body = source[start..end];

        int hide = body.IndexOf("HideMessageForMeAsync(", StringComparison.Ordinal);
        int remove = body.IndexOf("RemoveMessageLocal(", StringComparison.Ordinal);
        Assert.True(hide >= 0 && remove > hide, "RemoveMessageLocal must follow HideMessageForMeAsync");
        Assert.Contains("OpStatus.Ok", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionService_DeletesLocalRowOnlyAfterTheServerCall()
    {
        string source = Read("app", "Nx.Shell", "Services", "RoomManagementSessionService.cs");

        int hide = source.IndexOf("_socket.HideMessageForMeAsync(", StringComparison.Ordinal);
        int delete = source.IndexOf("_store.DeleteMessageAsync(", StringComparison.Ordinal);
        Assert.True(hide >= 0 && delete > hide, "DeleteMessageAsync must follow HideMessageForMeAsync");
    }

    [Fact]
    public void NoNewPartialFilesAreAddedForTheFacades()
    {
        string vm = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");
        string shell = Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services");

        Assert.Empty(Directory.GetFiles(vm, "WorkspaceViewModel*HideMessage*.cs"));
        Assert.Empty(Directory.GetFiles(shell, "SocketWorkspaceSession*HideMessage*.cs"));
    }
}
