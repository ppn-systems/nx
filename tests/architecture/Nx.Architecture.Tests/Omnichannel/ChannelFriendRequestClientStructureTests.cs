// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>The friend request client never logs or stores a phone number, and its constants match the server.</summary>
public sealed partial class ChannelFriendRequestClientStructureTests
{
    private static readonly string[] s_clientRoots = ["socket", "ui", "app", "wasm"];

    private static readonly string[] s_phoneFiles =
    [
        "IChannelFriendSocketClient.cs",
        "ChannelFriendSocketClient.cs",
        "IChannelFriendRequestClient.cs",
        "ChannelFriendRequestSessionService.cs",
        "ChannelFriendRequestDialogViewModel.cs",
    ];

    // Find-by-phone is manual and one at a time (no sweeps): a new caller anywhere in client code must be reviewed.
    [Fact]
    public void PhoneLookup_IsCalledOnlyByTheFriendRequestFlow()
    {
        string[] allowed =
        [
            "ui/Nx.UI.Core/Omnichannel/Abstractions/IChannelFriendRequestClient.cs",
            "ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/ChannelFriendRequestDialogViewModel.cs",
            "app/Nx.Shell/Services/Omnichannel/ChannelFriendRequestSessionService.cs",
        ];
        List<string> offenders = [];
        foreach (string file in s_clientRoots.SelectMany(r => ProductionFilesUnder(Path.Combine(RepositoryLayout.Root, r))))
        {
            string relative = RepositoryLayout.Relative(file);
            if (!relative.StartsWith("socket/Nx.Socket/", StringComparison.Ordinal)
                && !allowed.Contains(relative, StringComparer.Ordinal)
                && PhoneLookupMember().IsMatch(File.ReadAllText(file)))
            {
                offenders.Add(relative);
            }
        }

        Assert.True(offenders.Count == 0, "The phone lookup is called outside the friend request flow: " + string.Join(", ", offenders));
    }

    [Fact]
    public void PhoneNumber_IsNeverStoredOrFormattedByTheClient()
    {
        string[] files = [.. s_phoneFiles, "ChannelFriendRequestPoller.cs"];
        foreach (string name in files)
        {
            string text = File.ReadAllText(Find(name));
            Assert.False(PhoneToString().IsMatch(text), name + " formats the phone");
            Assert.False(PhoneInterpolation().IsMatch(text), name + " interpolates the phone");
            Assert.False(PhoneInException().IsMatch(text), name + " puts the phone in an exception");
        }

        // Everything in the client core and the release code but the texts, the client contract and the outcome text, which name both words by design.
        string[] wordsAllowed = ["IChannelFriendRequestClient.cs", "FriendRequestOutcomeText.cs"];
        string[] coreFiles = [.. RepositoryLayout.SourceFiles(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core"))
            .Concat(RepositoryLayout.SourceFiles(Path.Combine(RepositoryLayout.Root, "ui", "Nx.Releases")))
            .Where(f => !RepositoryLayout.Relative(f).StartsWith("ui/Nx.UI.Core/Localization/", StringComparison.Ordinal)
                && !wordsAllowed.Contains(Path.GetFileName(f), StringComparer.Ordinal))];
        Assert.Contains(coreFiles, f => Path.GetFileName(f) == "ChannelFriendRequestModels.cs");
        foreach (string file in coreFiles)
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
        Assert.Equal(Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend, UI.Core.Omnichannel.OmnichannelPermissions.FriendRequestSend);
        Assert.Equal(Domain.Omnichannel.Friends.ChannelFriendRequestPolicy.MaxGreetingChars, UI.Core.Channels.FriendRequestAvailability.MaxGreetingChars);
    }

    [GeneratedRegex(@"\b(FindByPhoneAsync|FindChannelFriendByPhoneAsync)\b")]
    private static partial Regex PhoneLookupMember();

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
