// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the removal of write-only server paths (push device last-success tracking, inbound event receive time)
/// and fails when a persistence-port method has no production caller.
/// </summary>
public sealed partial class StoreInterfaceCallerGuardTests
{
    private static readonly string[] s_skippedDirectories = ["bin", "obj", ".git", "node_modules", "TestResults"];

    // Key = Interface.Method, value = mandatory reason. Must stay empty: dead ports are deleted, not excused.
    private static readonly Dictionary<string, string> s_allowList = new(StringComparer.Ordinal);

    [Fact]
    public void StoreInterfaceCallerAllowList_IsEmpty()
        => Assert.True(
            s_allowList.Count == 0,
            "delete the dead method, its SQL and its double member instead of allow-listing it: " + string.Join(", ", s_allowList.Keys));

    [Fact]
    public void PushDevice_HasNoLastSuccessTracking()
    {
        Assert.Null(typeof(Nx.Domain.Push.PushDeviceRecord).GetProperty("LastSuccessAt"));
        Assert.Null(typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).GetMethod("MarkDeviceSuccessAsync"));

        List<string> hits = [];
        foreach (string layer in new[] { "server", "satellites" })
        {
            foreach (string file in EnumerateCs(Path.Combine(RepositoryLayout.Root, layer)))
            {
                string text = File.ReadAllText(file);
                if (text.Contains("last_success_at", StringComparison.Ordinal) || text.Contains("MarkDeviceSuccess", StringComparison.Ordinal))
                {
                    hits.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(hits.Count == 0, "Push device last-success tracking must stay deleted:\n" + string.Join('\n', hits));

        string migration = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root,
            "server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql"));
        Assert.Contains("DROP COLUMN IF EXISTS last_success_at", migration, StringComparison.Ordinal);
        Assert.Contains("push_device", migration, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\bPushSql\.ListActiveDevices\b|\bconst string ListActiveDevices\b", RegexOptions.CultureInvariant)]
    private static partial Regex ListActiveDevicesConstant();

    [Fact]
    public void DeletedTestOnlyPorts_StayDeleted()
    {
        Assert.Null(typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).GetMethod("ListActiveDevicesAsync"));
        Assert.Null(typeof(Nx.Abstractions.Persistence.Omnichannel.IRoutingSettingsStore).GetMethod("GetCycleAsync"));
        Assert.Null(typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).Assembly.GetType("Nx.Abstractions.Persistence.INotificationOutboxStore"));
        Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, "server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs")));
        Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, "server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs")));

        List<string> hits = [];
        foreach (string layer in new[] { "server", "satellites", "tests" })
        {
            foreach (string file in EnumerateCs(Path.Combine(RepositoryLayout.Root, layer)))
            {
                if (string.Equals(Path.GetFileName(file), "StoreInterfaceCallerGuardTests.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                if (text.Contains("ListActiveDevicesAsync", StringComparison.Ordinal)
                    || text.Contains("GetCycleAsync", StringComparison.Ordinal)
                    || text.Contains("INotificationOutboxStore", StringComparison.Ordinal)
                    || text.Contains("PostgresNotificationOutboxStore", StringComparison.Ordinal)
                    || text.Contains("ListNotificationOutbox", StringComparison.Ordinal)
                    || ListActiveDevicesConstant().IsMatch(text))
                {
                    hits.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(hits.Count == 0, "Deleted test-only store ports must stay deleted:\n" + string.Join('\n', hits));

        string autoAssign = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root,
            "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs"));
        Assert.Contains("RoutingSessionQueries.ReadCycleAsync", autoAssign, StringComparison.Ordinal);

        string pushStore = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root,
            "server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs"));
        Assert.Contains("NotificationOutboxEntry", pushStore, StringComparison.Ordinal);
    }

    [Fact]
    public void InboundEventRecord_HasNoReceivedAtMember()
        => Assert.Null(typeof(Nx.Domain.Omnichannel.InboundEventRecord).GetProperty("ReceivedAt"));

    [Fact]
    public void StoreInterfaceMethods_EachHaveAProductionCaller()
    {
        List<(string Path, string Text)> sources = [];
        foreach (string layer in RepositoryLayout.Layers)
        {
            foreach (string file in EnumerateCs(Path.Combine(RepositoryLayout.Root, layer)))
            {
                sources.Add((RepositoryLayout.Relative(file), File.ReadAllText(file)));
            }
        }

        StoreInterfaceScanner.Result result = StoreInterfaceScanner.Scan(sources, s_allowList);

        Assert.True(
            result.Uncalled.Count == 0,
            "Persistence-port methods without a production caller; delete the method, its SQL and its double member, (the allow-list must stay empty):\n"
            + string.Join('\n', result.Uncalled));
        Assert.True(
            result.StaleAllowList.Count == 0,
            "Allow-list entries that now have a production caller or no longer exist; remove them:\n"
            + string.Join('\n', result.StaleAllowList));
    }

    [Fact]
    public void StoreInterfaceScanner_FlagsUncalledMethod_AndHonoursCallerAndAllowList()
    {
        const string declaration = "public interface IFooStore\n{\n    /// <summary>Foo.</summary>\n    Task FooAsync(int x);\n}\n";
        const string interfacePath = "server/Nx.Abstractions/Persistence/IFooStore.cs";
        Dictionary<string, string> none = [];

        StoreInterfaceScanner.Result flagged = StoreInterfaceScanner.Scan([(interfacePath, declaration)], none);
        Assert.Equal(["IFooStore.FooAsync"], flagged.Uncalled);

        StoreInterfaceScanner.Result called = StoreInterfaceScanner.Scan(
            [(interfacePath, declaration), ("server/Nx.Application/Svc.cs", "class S { void M(IFooStore x) { x.FooAsync(1); } }")],
            none);
        Assert.Empty(called.Uncalled);

        StoreInterfaceScanner.Result chained = StoreInterfaceScanner.Scan(
            [(interfacePath, declaration), ("server/Nx.Application/Svc.cs", "class S { void M(IFooStore x) { x\n    .FooAsync(1); } }")],
            none);
        Assert.Empty(chained.Uncalled);

        StoreInterfaceScanner.Result commentOnly = StoreInterfaceScanner.Scan(
            [(interfacePath, declaration), ("server/Nx.Application/Svc.cs", "class S { /* x.FooAsync(1); */ // x.FooAsync(1);\n}")],
            none);
        Assert.Equal(["IFooStore.FooAsync"], commentOnly.Uncalled);

        StoreInterfaceScanner.Result testOnly = StoreInterfaceScanner.Scan(
            [(interfacePath, declaration), ("tests/server/FooTests.cs", "class T { void M(IFooStore x) { x.FooAsync(1); } }")],
            none);
        Assert.Equal(["IFooStore.FooAsync"], testOnly.Uncalled);

        Dictionary<string, string> allow = new(StringComparer.Ordinal) { ["IFooStore.FooAsync"] = "reason" };
        StoreInterfaceScanner.Result allowed = StoreInterfaceScanner.Scan([(interfacePath, declaration)], allow);
        Assert.Empty(allowed.Uncalled);
        Assert.Empty(allowed.StaleAllowList);

        StoreInterfaceScanner.Result stale = StoreInterfaceScanner.Scan(
            [(interfacePath, declaration), ("server/Nx.Application/Svc.cs", "class S { void M(IFooStore x) { x.FooAsync(1); } }")],
            allow);
        Assert.Equal(["IFooStore.FooAsync"], stale.StaleAllowList);

        Dictionary<string, string> blank = new(StringComparer.Ordinal) { ["IFooStore.FooAsync"] = " " };
        _ = Assert.Throws<ArgumentException>(() => StoreInterfaceScanner.Scan([(interfacePath, declaration)], blank));
    }

    private static IEnumerable<string> EnumerateCs(string root)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string[] segments = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!segments.Any(static s => s_skippedDirectories.Contains(s, StringComparer.Ordinal)))
            {
                yield return file;
            }
        }
    }
}

/// <summary>Finds async persistence-port methods that no production file calls.</summary>
internal static partial class StoreInterfaceScanner
{
    private const string PortRoot = "server/Nx.Abstractions/Persistence/";

    internal sealed record Result(IReadOnlyList<string> Uncalled, IReadOnlyList<string> StaleAllowList);

    public static Result Scan(IReadOnlyList<(string Path, string Text)> sources, IReadOnlyDictionary<string, string> allowList)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(allowList);

        foreach ((string key, string reason) in allowList)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new ArgumentException($"Allow-list entry '{key}' needs a reason.", nameof(allowList));
            }
        }

        List<(string Path, string Text)> stripped = [.. sources.Select(static s => (s.Path, StripComments(s.Text)))];
        List<(string Path, string Text)> production = [.. stripped.Where(static s => IsProduction(s.Path))];

        List<string> uncalled = [];
        HashSet<string> declared = new(StringComparer.Ordinal);
        HashSet<string> calledDeclared = new(StringComparer.Ordinal);

        foreach ((string path, string text) in stripped)
        {
            if (!path.StartsWith(PortRoot, StringComparison.Ordinal))
            {
                continue;
            }

            MatchCollection interfaces = InterfaceRegex().Matches(text);
            for (int i = 0; i < interfaces.Count; i++)
            {
                int start = interfaces[i].Index;
                int end = i + 1 < interfaces.Count ? interfaces[i + 1].Index : text.Length;
                string interfaceName = interfaces[i].Groups["name"].Value;
                string body = text[start..end];

                foreach (string method in MemberRegex().Matches(body).Select(static m => m.Groups["name"].Value).Distinct(StringComparer.Ordinal))
                {
                    string key = interfaceName + "." + method;
                    _ = declared.Add(key);
                    Regex call = new(@"\.\s*" + Regex.Escape(method) + @"\b", RegexOptions.CultureInvariant);
                    bool hasCaller = production.Any(p => !string.Equals(p.Path, path, StringComparison.Ordinal) && call.IsMatch(p.Text));
                    if (hasCaller)
                    {
                        _ = calledDeclared.Add(key);
                    }

                    if (!hasCaller && !allowList.ContainsKey(key))
                    {
                        uncalled.Add(key);
                    }
                }
            }
        }

        List<string> stale = [.. allowList.Keys.Where(k => !declared.Contains(k) || calledDeclared.Contains(k)).Order(StringComparer.Ordinal)];
        uncalled.Sort(StringComparer.Ordinal);
        return new Result(uncalled, stale);
    }

    private static bool IsProduction(string path)
    {
        int slash = path.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && RepositoryLayout.Layers.Contains(path[..slash], StringComparer.Ordinal);
    }

    private static string StripComments(string text)
        => LineComment().Replace(BlockComment().Replace(text, string.Empty), string.Empty);

    [GeneratedRegex(@"\binterface\s+(?<name>I\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex InterfaceRegex();

    [GeneratedRegex(@"(?m)^\s+(?:Task|ValueTask)\b.*?\s(?<name>\w+)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex MemberRegex();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex BlockComment();

    [GeneratedRegex(@"//[^\r\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineComment();
}
