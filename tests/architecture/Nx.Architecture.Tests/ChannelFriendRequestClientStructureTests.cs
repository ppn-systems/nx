// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the placement, privacy and polling rules of the Zalo friend request client. File-based: the architecture project does not reference the UI projects.</summary>
public sealed partial class ChannelFriendRequestClientStructureTests
{
    private static readonly string[] s_clientRoots = ["client", "ui", "app", "wasm"];

    private static readonly string[] s_phoneFiles =
    [
        "IChannelFriendSocketClient.cs",
        "SocketSession.ChannelFriends.cs",
        "IChannelFriendRequestClient.cs",
        "ChannelFriendRequestSessionService.cs",
        "ChannelFriendRequestModalViewModel.cs",
    ];

    [Fact]
    public void PhoneCarryingFiles_AreTheFourAllowed()
    {
        List<string> offenders = [];
        foreach (string file in ProductionFiles())
        {
            string name = Path.GetFileName(file);
            if (Array.IndexOf(s_phoneFiles, name) >= 0)
            {
                continue;
            }

            // The wire bound constant (FindChannelFriendByPhone.MaxPhone) carries no phone and is read by the availability policy.
            string text = WireBoundReference().Replace(File.ReadAllText(file), string.Empty);
            if (PhoneIdentifier().IsMatch(text))
            {
                offenders.Add(Path.GetRelativePath(RepositoryLayout.Root, file));
            }
        }

        Assert.True(offenders.Count == 0, "The phone lookup is named outside the allowed files: " + string.Join(", ", offenders));
    }

    [Fact]
    public void PhoneNeverLoggedStoredOrFormatted()
    {
        string[] forbidden =
        [
            "ILogger", "Logger", "Log.", "Debug.", "Trace.", "Console.", "Telemetry", "Activity", "Preferences",
            "SecureStorage", "LocalStore", "File.", "JsonSerializer",
        ];
        string[] files = [.. s_phoneFiles, "ChannelFriendRequestPoller.cs"];
        foreach (string name in files)
        {
            string text = File.ReadAllText(Find(name));
            foreach (string token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), name + " contains " + token);
            }

            Assert.False(PhoneToString().IsMatch(text), name + " formats the phone");
            Assert.False(PhoneInterpolation().IsMatch(text), name + " interpolates the phone");
            Assert.False(PhoneInException().IsMatch(text), name + " puts the phone in an exception");
        }

        string coreModels = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Models");
        foreach (string file in Directory.EnumerateFiles(coreModels, "*.cs", SearchOption.AllDirectories))
        {
            foreach (string line in File.ReadAllLines(file))
            {
                Assert.False(line.Contains("FriendRequest", StringComparison.Ordinal) && line.Contains("Phone", StringComparison.Ordinal), file + ": " + line);
            }
        }

        string storage = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Storage");
        foreach (string file in ProductionFilesUnder(storage))
        {
            Assert.DoesNotContain("FriendRequest", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PhoneIsClearedInEveryLifecycleExit()
    {
        string text = File.ReadAllText(Find("ChannelFriendRequestModalViewModel.cs"));
        foreach (string method in new[] { "Close", "Dispose", "SendAsync" })
        {
            string body = MethodBody(text, method);
            // Close and Dispose clear through ResetSession, which assigns the empty phone itself.
            if (method != "SendAsync")
            {
                body += MethodBody(text, "ResetSession");
            }

            Assert.Contains("this.PhoneInput = string.Empty", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Polling_IsBounded()
    {
        string poller = File.ReadAllText(Find("ChannelFriendRequestPoller.cs"));
        Assert.Contains("Window", poller, StringComparison.Ordinal);
        Assert.Contains("Interval", poller, StringComparison.Ordinal);
        Assert.Contains("Task.Delay(Interval, time, ct)", poller, StringComparison.Ordinal);
        Assert.Contains("GetElapsedTime", poller, StringComparison.Ordinal);
        Assert.Contains("GetTimestamp", poller, StringComparison.Ordinal);
        foreach (string banned in new[] { "while (true)", "for (;;)", "Thread.Sleep", "Task.Run" })
        {
            Assert.DoesNotContain(banned, poller, StringComparison.Ordinal);
        }

        foreach (string file in ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, "ui")).Concat(ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, "app"))))
        {
            string name = Path.GetFileName(file);
            if (name is "ChannelFriendRequestPoller.cs" or "ChannelFriendRequestSessionService.cs" or "IChannelFriendRequestClient.cs")
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.False(ClientGet().IsMatch(text) && text.Contains("IChannelFriendRequestClient", StringComparison.Ordinal), name + " polls outside the poller");
        }
    }

    [Fact]
    public void Availability_IsCapabilityDrivenAndExplicit()
    {
        string availability = File.ReadAllText(Find("FriendRequestAvailability.cs"));
        Assert.Contains("ChannelCapabilitiesTable.For(", availability, StringComparison.Ordinal);
        Assert.Contains(".FriendRequests", availability, StringComparison.Ordinal);
        Assert.DoesNotContain("ChannelKind.", availability, StringComparison.Ordinal);

        string permissions = File.ReadAllText(Find("OmnichannelPermissions.cs"));
        foreach (string banned in new[] { "\"*\"", "StartsWith", "Wildcard", ".*" })
        {
            Assert.DoesNotContain(banned, permissions, StringComparison.Ordinal);
        }

        string server = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Identity", "Permissions.cs"));
        Assert.Equal(Literal(server, "OmnichannelFriendRequestSend"), Literal(permissions, "FriendRequestSend"));
    }

    [Fact]
    public void GreetingBound_MatchesServerPolicy()
    {
        string client = File.ReadAllText(Find("FriendRequestAvailability.cs"));
        string server = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "ChannelFriendRequestPolicy.cs"));
        Assert.Equal(GreetingConst().Match(server).Groups[1].Value, GreetingConst().Match(client).Groups[1].Value);
        Assert.Equal("120", GreetingConst().Match(client).Groups[1].Value);
    }

    [Fact]
    public void Facade_DoesNotGrow()
    {
        string[] names = ["FindChannelFriendByPhone", "SendChannelFriendRequest", "UndoChannelFriendRequest", "GetChannelFriendRequest"];
        string[] facades =
        [
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services"), "SocketWorkspaceSession*.cs"),
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace"), "WorkspaceViewModel*.cs"),
        ];
        foreach (string file in facades)
        {
            string text = File.ReadAllText(file);
            foreach (string name in names)
            {
                Assert.DoesNotContain(name, text, StringComparison.Ordinal);
            }
        }

        Assert.Contains("IChannelFriendSocketClient", File.ReadAllText(Find("ISocketSession.cs")), StringComparison.Ordinal);
        string omni = File.ReadAllText(Find("IOmnichannelSocketClient.cs"));
        foreach (string name in names)
        {
            Assert.DoesNotContain(name, omni, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FriendRequestClient_IsAbstractOnTheInterface()
    {
        string text = File.ReadAllText(Find("IOmnichannelWorkspaceSession.cs"));
        Match member = ClientMember().Match(text);
        Assert.True(member.Success);
        Assert.Equal("{ get; }", member.Groups[1].Value);
        Assert.DoesNotContain("FriendRequestClient =>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SingleEntryAndSingleModal()
    {
        string details = File.ReadAllText(Find("ConversationDetailsView.axaml"));
        string workspace = File.ReadAllText(Find("WorkspaceView.axaml"));
        Assert.Equal(1, CountOf(details, "ChannelFriendRequestModal.OpenCommand"));
        Assert.Equal(1, CountOf(workspace, "<views:ChannelFriendRequestModalView"));
    }

    [Fact]
    public void ContractExemptionsStayRemoved()
    {
        string text = File.ReadAllText(Find("ContractUsageStructureTests.cs"));
        foreach (string name in new[] { "FindChannelFriendByPhone", "SendChannelFriendRequest", "UndoChannelFriendRequest", "GetChannelFriendRequest", "ChannelFriendRequestStartedReply", "GetChannelFriendRequestReply" })
        {
            Assert.DoesNotContain(name, text, StringComparison.Ordinal);
        }
    }

    private static int CountOf(string text, string token)
    {
        int count = 0;
        int index = text.IndexOf(token, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(token, index + token.Length, StringComparison.Ordinal);
        }

        return count;
    }

    private static string Literal(string source, string constName)
    {
        int at = source.IndexOf(constName, StringComparison.Ordinal);
        Assert.True(at >= 0, constName);
        Match m = ConstLiteral().Match(source, at + constName.Length);
        Assert.True(m.Success, constName);
        return m.Groups[1].Value;
    }

    private static string MethodBody(string text, string name)
    {
        int head = text.IndexOf("void " + name + "(", StringComparison.Ordinal);
        if (head < 0)
        {
            head = text.IndexOf("Task " + name + "(", StringComparison.Ordinal);
        }

        Assert.True(head >= 0, name);
        int open = text.IndexOf('{', head);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return text.Substring(open, i - open + 1);
            }
        }

        throw new InvalidOperationException(name);
    }

    [GeneratedRegex(@"FindChannelFriendByPhone\.MaxPhone\b")]
    private static partial Regex WireBoundReference();

    [GeneratedRegex(@"\b(FindChannelFriendByPhone|FindByPhoneAsync|FindChannelFriendByPhoneAsync)\b")]
    private static partial Regex PhoneIdentifier();

    [GeneratedRegex(@"[Pp]hone\w*\.ToString\(")]
    private static partial Regex PhoneToString();

    [GeneratedRegex("\\$\"[^\"]*\\{[^}]*[Pp]hone")]
    private static partial Regex PhoneInterpolation();

    [GeneratedRegex(@"Exception\([^)]*[Pp]hone")]
    private static partial Regex PhoneInException();

    [GeneratedRegex(@"[Cc]lient\??\.GetAsync\(")]
    private static partial Regex ClientGet();

    [GeneratedRegex(@"MaxGreetingChars = (\d+);")]
    private static partial Regex GreetingConst();

    [GeneratedRegex(@"IChannelFriendRequestClient\? FriendRequestClient\s*(\{ get; \}|=>)")]
    private static partial Regex ClientMember();

    [GeneratedRegex("\\G\\s*=\\s*\"([^\"]*)\"")]
    private static partial Regex ConstLiteral();

    private static string Find(string fileName)
    {
        string[] hits = [.. s_clientRoots.Concat(["server", "tests"]).SelectMany(r => ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, r), includeTests: true)).Where(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.Ordinal))];
        Assert.True(hits.Length == 1, fileName + " matches " + hits.Length + " files");
        return hits[0];
    }

    private static IEnumerable<string> ProductionFiles()
        => s_clientRoots.SelectMany(r => ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, r)));

    private static IEnumerable<string> ProductionFilesUnder(string root, bool includeTests = false)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && (includeTests || !f.Contains(Path.DirectorySeparatorChar + "tests" + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
    }
}
