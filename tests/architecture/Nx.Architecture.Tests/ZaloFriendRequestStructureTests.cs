// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for Zalo find-by-phone and friend requests (prompt 321): no personal data in logs, one error map, no sweeps, capability-driven, explicit permission, kill switch off by default.</summary>
public sealed partial class ZaloFriendRequestStructureTests
{
    private const string ErrorMap = "satellites/Nx.Connector.Zalo/Commands/ZaloFriendErrorMap.cs";
    private const string Service = "server/Nx.Application/Omnichannel/Friends/ChannelFriendRequestService.cs";
    private const string Handlers = "server/Nx.Handlers/Omnichannel/OmnichannelFriendRequestHandlers.cs";
    private const string Migration = "server/Nx.Infrastructure/Migrations/Scripts/0026_channel_friend_request.sql";

    private const string Sql = "server/Nx.Infrastructure/Persistence/Omnichannel/ChannelFriendRequestSql.cs";
    private const string Store = "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelFriendRequestStore.cs";
    private const string UndoMigration = "server/Nx.Infrastructure/Migrations/Scripts/0028_channel_friend_request_undo.sql";
    private const string UndoHandler = "satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs";
    private const string UndoPort = "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs";
    private const string UndoApi = "UndoFriendRequestAsync";

    private static readonly string[] s_logFiles =
    [
        "server/Nx.Application/Omnichannel/Friends/ChannelFriendRequestLogging.cs",
        Service,
        Handlers,
        "satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs",
        ErrorMap,
        "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelFriendRequestStore.cs",
    ];

    private static readonly string[] s_sweepApis =
    [
        "GetAllFriendsAsync", "GetSentFriendRequestsAsync", "GetFriendRecommendationsAsync", "GetFriendRequestStatusAsync",
        "AcceptFriendRequestAsync", "RejectFriendRequestAsync",
    ];

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void CompleteUndoExpiredBranchRequiresFailedStatus()
    {
        string sql = Read(Sql);
        Assert.DoesNotContain("OR error_code = 'expired'", sql, StringComparison.Ordinal);
        Assert.Contains("status = $9 AND error_code = 'expired'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Logging_NeverNamesPersonalData()
    {
        foreach (string file in s_logFiles)
        {
            Assert.False(LogsPersonalData(StripComments(Read(file))), file);
        }

        string logging = Read("server/Nx.Application/Omnichannel/Friends/ChannelFriendRequestLogging.cs");
        Assert.DoesNotMatch(StringLogParamRegex(), logging);
    }

    [Fact]
    public void ProviderFailureInterpretation_LivesOnlyInTheErrorMap()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        foreach (string path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(RepositoryLayout.Root, path).Replace('\\', '/');
            if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal) || rel == ErrorMap)
            {
                continue;
            }

            Assert.False(InterpretsProviderFailure(File.ReadAllText(path)), rel);
        }
    }

    [Fact]
    public void ConnectorSources_NeverCallSweepOrInboxApis()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        foreach (string path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(path);
            foreach (string api in s_sweepApis)
            {
                Assert.DoesNotContain(api, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ConnectorSources_CallUndoOnlyFromTheFriendCommandHandler()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Connector.Zalo");
        foreach (string path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(RepositoryLayout.Root, path).Replace('\\', '/');
            if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(path);
            if (rel == UndoHandler)
            {
                Assert.Equal(1, CountOccurrences(text, "_api.UndoFriendRequestAsync("));
                Assert.Equal(1, CountOccurrences(text, UndoApi + "("));
                continue;
            }

            if (rel == UndoPort)
            {
                continue;
            }

            Assert.False(NamesUndoApi(text), rel);
        }
    }

    [Fact]
    public void ServiceAndPackets_AreOneAtATime()
    {
        MethodInfo[] methods = typeof(IChannelFriendRequestService).GetMethods();
        Assert.Equal(4, methods.Length);
        foreach (MethodInfo method in methods)
        {
            foreach (ParameterInfo p in method.GetParameters())
            {
                Assert.False(IsCollection(p.ParameterType), method.Name + "." + p.Name);
                Assert.False(p.ParameterType == typeof(string) && p.Name is not ("phone" or "greeting"), method.Name + "." + p.Name);
            }
        }

        foreach (Type packet in new[] { typeof(FindChannelFriendByPhone), typeof(SendChannelFriendRequest), typeof(UndoChannelFriendRequest), typeof(GetChannelFriendRequest) })
        {
            Assert.DoesNotContain(packet.GetProperties(), p => IsCollection(p.PropertyType));
        }

        Assert.DoesNotContain(typeof(UndoChannelFriendRequest).GetProperties(), p => p.PropertyType == typeof(string));
    }

    [Fact]
    public void Undo_NeverRefundsTheCapOrTheCooldown()
    {
        string sql = Read(Sql);
        Assert.False(CapOrCooldownFiltersStatus(sql));
        Assert.DoesNotMatch(DestructiveSqlRegex(), sql);
        Assert.DoesNotMatch(DestructiveSqlRegex(), Read(UndoMigration));
        Assert.DoesNotContain("phone", Read(UndoMigration), StringComparison.OrdinalIgnoreCase);

        string body = MethodBody(Read(Service), "StartUndoAsync");
        Assert.DoesNotContain("TryReserveAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("DailyCap", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_ExpiryCoversTheUndoCommandKind()
    {
        string store = MethodBody(Read(Store), "ExpireStaleAsync");
        Assert.Contains("ConnectorCommandKind.UndoFriendRequest", store, StringComparison.Ordinal);
        Assert.Contains("$14", Read(Sql), StringComparison.Ordinal);
    }

    [Fact]
    public void PersonalData_IsNeverStoredOrEchoed()
    {
        string sql = Read(Migration);
        Assert.DoesNotContain("phone", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE ON omni_channel_friend_request TO nx_app", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(DestructiveSqlRegex(), sql);

        Assert.DoesNotContain(typeof(ChannelFriendRequestRecord).GetProperties(), p => IsPersonalName(p.Name) && p.Name != "ProviderUserId");
        Assert.DoesNotContain(typeof(ChannelFriendRequestStartedReply).GetProperties(), p => IsPersonalName(p.Name));
        Assert.DoesNotContain(typeof(GetChannelFriendRequestReply).GetProperties(), p => IsPersonalName(p.Name) && p.Name != "DisplayName");
    }

    [Fact]
    public void Policy_IsCapabilityDriven()
    {
        string service = Read(Service);
        Assert.False(NamesPlatform(service));
        Assert.Contains(".FriendRequests", service, StringComparison.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "server/Nx.Domain/Omnichannel"), "ChannelFriend*.cs"))
        {
            Assert.False(NamesPlatform(File.ReadAllText(file)), file);
        }
    }

    [Fact]
    public void Permission_IsExplicitAndHandlersDoNotShortcutIt()
    {
        string service = Read(Service);
        Assert.True(Regex.Count(service, "Permissions\\.OmnichannelFriendRequestSend", RegexOptions.None, TimeSpan.FromSeconds(2)) >= 2);
        Assert.DoesNotContain("Permissions.OmnichannelChannelAccountManage", service, StringComparison.Ordinal);
        Assert.DoesNotMatch(RequirePermissionAttributeRegex(), Read(Handlers));
    }

    [Fact]
    public void KillSwitch_DefaultsOff()
    {
        Assert.False(ChannelFriendRequestSettings.Default.Enabled);
        Assert.Contains("FriendRequests { get; init; } = ChannelFriendRequestSettings.Default;", Read("server/Nx.Host/Configuration/HostOptions.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Opcodes_AreTheReservedRange()
    {
        Assert.Equal(0x4070, OmnichannelOpCode.FindChannelFriendByPhone);
        Assert.Equal(0x4071, OmnichannelOpCode.ChannelFriendRequestStartedReply);
        Assert.Equal(0x4072, OmnichannelOpCode.SendChannelFriendRequest);
        Assert.Equal(0x4073, OmnichannelOpCode.UndoChannelFriendRequest);
        Assert.Equal(7, (int)ChannelFriendRequestStatus.Withdrawn);
        Assert.Equal(0x4074, OmnichannelOpCode.GetChannelFriendRequest);
        Assert.Equal(0x4075, OmnichannelOpCode.GetChannelFriendRequestReply);
    }

    [Fact]
    public void Detectors_FlagKnownBadInput()
    {
        Assert.True(LogsPersonalData("logger.LogInformation(\"found {Phone}\", phone);"));
        Assert.True(LogsPersonalData("Log.Finished(logger, greeting);"));
        Assert.False(LogsPersonalData("Log.Finished(logger, organizationId, requestId);"));
        Assert.True(InterpretsProviderFailure("if (code == 1004) { }"));
        Assert.True(InterpretsProviderFailure("msg.Contains(\"rate limit\")"));
        Assert.False(InterpretsProviderFailure("var port = 14040;"));
        Assert.True(NamesPlatform("kind == ChannelKind.ZaloPersonal"));
        Assert.False(NamesPlatform("caps.FriendRequests"));
        Assert.True(IsCollection(typeof(string[])));
        Assert.True(IsCollection(typeof(System.Collections.Generic.List<Guid>)));
        Assert.False(IsCollection(typeof(string)));
        Assert.Matches(StringLogParamRegex(), "Action<ILogger, Guid, string, Exception?> x");
        Assert.True(NamesUndoApi("await client.UndoFriendRequestAsync(session, id, ct);"));
        Assert.False(NamesUndoApi("await client.SendSeenV2Async(session, id, ct);"));
        Assert.True(CapOrCooldownFiltersStatus("internal const string CountInWindow = \"\"\"\nSELECT count(*) FROM t WHERE kind = $3 AND status <> 7;\n\"\"\";"));
        Assert.False(CapOrCooldownFiltersStatus("internal const string CountInWindow = \"\"\"\nSELECT count(*) FROM t WHERE kind = $3;\n\"\"\";\ninternal const string CooldownActive = \"\"\"\nSELECT 1 FROM t WHERE kind = $5;\n\"\"\";\ninternal const string BlockStreak = \"\"\"\nWHERE status = $4;\n\"\"\";"));
        Assert.Equal(2, CountOccurrences("aXaXb", "aX"));
        Assert.Contains("TryReserveAsync(", MethodBody("void StartUndoAsync() { this.TryReserveAsync(); } void Other() { }", "StartUndoAsync"), StringComparison.Ordinal);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static bool NamesUndoApi(string text) => text.Contains(UndoApi, StringComparison.Ordinal);

    // The text of the two constants that count toward the daily cap and the cooldown must not name a status column.
    private static bool CapOrCooldownFiltersStatus(string sql)
    {
        foreach (string constant in new[] { "CountInWindow", "CooldownActive" })
        {
            int start = sql.IndexOf("string " + constant + " =", StringComparison.Ordinal);
            if (start < 0)
            {
                return true;
            }

            int end = sql.IndexOf("\"\"\";", sql.IndexOf("\"\"\"", start, StringComparison.Ordinal) + 3, StringComparison.Ordinal);
            if (end < 0 || sql[start..end].Contains("status", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // Extracts a method body by brace matching, from the first occurrence of the method name after "Task".
    private static string MethodBody(string source, string name)
    {
        int at = source.IndexOf(name + "(", StringComparison.Ordinal);
        Assert.True(at >= 0, name);
        int open = source.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[open..(i + 1)];
            }
        }

        return source[open..];
    }

    private static string StripComments(string text) => CommentRegex().Replace(text, string.Empty);

    private static bool LogsPersonalData(string text) => PersonalLogRegex().IsMatch(text);

    private static bool InterpretsProviderFailure(string text) => ProviderCodeRegex().IsMatch(text);

    private static bool NamesPlatform(string text) => PlatformRegex().IsMatch(text);

    private static bool IsPersonalName(string name)
        => name.Contains("Phone", StringComparison.Ordinal) || name.Contains("Greeting", StringComparison.Ordinal)
        || name.Contains("ProviderUserId", StringComparison.Ordinal) || name == "Uid" || name == "DisplayName";

    private static bool IsCollection(Type type)
        => type != typeof(string) && (type.IsArray || type.GetInterfaces().Any(i => i == typeof(System.Collections.IEnumerable)));

    [GeneratedRegex(@"(Log\w*|logger)\b[^;]*\b(phone|greeting|providerUserId|uid|displayName)\b|\{(Phone|Greeting|ProviderUserId|Uid|DisplayName)\}", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PersonalLogRegex();

    [GeneratedRegex(@"\b(216|227|1004|1005)\b|""429""|rate limit", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ProviderCodeRegex();

    [GeneratedRegex(@"ChannelKind\.(ZaloPersonal|FacebookPage)", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PlatformRegex();

    [GeneratedRegex(@"ILogger\s*,[^>]*\bstring\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex StringLogParamRegex();

    [GeneratedRegex(@"//[^\n]*", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"\bDROP\s+(TABLE|COLUMN)\b|\bTRUNCATE\b|\bDELETE\s+FROM\b", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex DestructiveSqlRegex();

    [GeneratedRegex(@"^\s*\[RequirePermission", RegexOptions.Multiline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex RequirePermissionAttributeRegex();
}
