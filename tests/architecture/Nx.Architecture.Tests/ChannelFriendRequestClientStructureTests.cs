// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The friend request client never logs or stores a phone number, and its constants match the server.</summary>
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
    public void PhoneNumber_IsNeverLoggedStoredOrFormattedByTheClient()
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
    public void ClientPermissionNodeAndGreetingBound_MatchTheServer()
    {
        Assert.Equal(Domain.Identity.Permissions.OmnichannelFriendRequestSend, UI.Core.Models.OmnichannelPermissions.FriendRequestSend);
        Assert.Equal(Domain.Omnichannel.ChannelFriendRequestPolicy.MaxGreetingChars, UI.Core.Channels.FriendRequestAvailability.MaxGreetingChars);
    }

    [GeneratedRegex(@"[Pp]hone\w*\.ToString\(")]
    private static partial Regex PhoneToString();

    [GeneratedRegex("\\$\"[^\"]*\\{[^}]*[Pp]hone")]
    private static partial Regex PhoneInterpolation();

    [GeneratedRegex(@"Exception\([^)]*[Pp]hone")]
    private static partial Regex PhoneInException();

    private static string Find(string fileName)
    {
        string[] hits = [.. s_clientRoots.Concat(["server", "tests"]).SelectMany(r => ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, r), includeTests: true)).Where(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.Ordinal))];
        Assert.True(hits.Length == 1, fileName + " matches " + hits.Length + " files");
        return hits[0];
    }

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
