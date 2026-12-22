// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the placement, privacy and polling rules of the Zalo friend request client.</summary>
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
    public void Polling_HappensOnlyInThePoller()
    {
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
        => Assert.Equal(Domain.Omnichannel.ChannelFriendRequestPolicy.MaxGreetingChars, UI.Core.Channels.FriendRequestAvailability.MaxGreetingChars);

    private static string Literal(string source, string constName)
    {
        int at = source.IndexOf(constName, StringComparison.Ordinal);
        Assert.True(at >= 0, constName);
        Match m = ConstLiteral().Match(source, at + constName.Length);
        Assert.True(m.Success, constName);
        return m.Groups[1].Value;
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
