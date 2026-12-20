// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the Avalonia client reading the capability and presentation tables instead of naming a platform.</summary>
public sealed partial class ClientChannelKindGuardTests
{
    /// <summary>Files allowed to name a platform; each entry must stay live (see <see cref="AllowList_EntriesAreLive"/>).</summary>
    private static readonly string[] s_allowList =
    [
        // The one client presentation table: one row per platform.
        "ui/Nx.UI.Core/Channels/ChannelPresentationTable.cs",

        // Design-time seed data: assigns kinds to sample rooms, never branches on them.
        "ui/Nx.UI.Showcase/ShowcaseSeedCatalog.cs",

        // The two platform-icon identity flags (their axaml blocks are not data-driven yet; follow-up debt).
        "ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs",
    ];

    [Fact]
    public void Ui_And_Shell_NameNoPlatform_OutsideTheAllowList()
    {
        List<string> offenders = [];
        foreach (string file in ScannedFiles())
        {
            string relative = Relative(file);
            if (s_allowList.Contains(relative, StringComparer.Ordinal))
            {
                continue;
            }

            if (PlatformName().IsMatch(File.ReadAllText(file)))
            {
                offenders.Add(relative);
            }
        }

        Assert.True(offenders.Count == 0, "Files naming a platform outside the allow-list: " + string.Join(", ", offenders));
    }

    [Fact]
    public void AllowList_EntriesAreLive()
    {
        foreach (string entry in s_allowList)
        {
            string path = Path.Combine(RepositoryLayout.Root, entry);
            Assert.True(File.Exists(path), entry + " no longer exists; remove the stale allow-list entry.");
            Assert.True(PlatformName().IsMatch(File.ReadAllText(path)), entry + " no longer names a platform; remove the stale allow-list entry.");
        }
    }

    [Fact]
    public void ScannedFiles_AreNotEmpty_AndPlatformRegexDetectsKnownBadStrings()
    {
        string[] relative = [.. ScannedFiles().Select(Relative)];
        Assert.Contains(relative, static r => r.StartsWith("ui/", StringComparison.Ordinal) && r.EndsWith(".cs", StringComparison.Ordinal));
        Assert.Contains(relative, static r => r.StartsWith("ui/", StringComparison.Ordinal) && r.EndsWith(".axaml", StringComparison.Ordinal));
        Assert.Contains(relative, static r => r.StartsWith("app/Nx.Shell/", StringComparison.Ordinal));

        foreach (string bad in new[]
        {
            "kind == ChannelKind.ZaloPersonal",
            "kind.Equals(ChannelKind.FacebookPage)",
            "flag ? ChannelKind.ZaloPersonal : x",
            "kind is ChannelKind.FacebookPage",
            "kind > ChannelKind.ZaloPersonal",
        })
        {
            Assert.True(PlatformName().IsMatch(bad), bad);
        }

        Assert.DoesNotMatch(PlatformName(), "ChannelKind kind;");
    }

    [Fact]
    public void Ui_And_Shell_DoNotSwitchOnAChannelKind()
    {
        List<string> offenders = [];
        foreach (string file in ScannedFiles().Where(static f => f.EndsWith(".cs", StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file);
            if (ExternalChannelSwitch().IsMatch(text) || (text.Contains("ChannelKind", StringComparison.Ordinal) && KindSwitch().IsMatch(text)))
            {
                offenders.Add(Relative(file));
            }
        }

        Assert.True(offenders.Count == 0, "Files switching on a channel kind: " + string.Join(", ", offenders));

        AssertContainsAny("ui/Nx.UI.ViewModels/Timeline/MessageActionPolicy.cs", "ChannelCapabilitiesTable.For(");
        AssertContainsAny("ui/Nx.UI.ViewModels/Workspace/ComposerAttachmentPolicy.cs", "ChannelContentGate.Evaluate(");
        AssertContainsAny("ui/Nx.UI.ViewModels/Timeline/ReactionBarBuilder.cs", "ChannelPresentationTable.For(");
        AssertContainsAny("app/Nx.Shell/Services/ChannelRecallSessionService.cs", "ChannelCapabilitiesTable.For(");
        AssertContainsAny("app/Nx.Shell/Services/ChannelReactionSessionService.cs", "ChannelPresentationTable.For(");
        AssertContainsAny("app/Nx.Shell/Services/AttachmentSessionService.cs", "ChannelContentGate.Evaluate(");
        AssertContainsAny("app/Nx.Shell/Services/ChannelAccountRegistry.cs", "ChannelCapabilitiesTable.For(");
        AssertContainsAny("app/Nx.Shell/Services/OmnichannelModelMapper.cs", "ChannelPresentationTable.For(");
    }

    [Fact]
    public void ClientEnum_ExternalChannelKind_StaysDeleted()
        => Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Core", "Models", "ExternalChannelKind.cs")));

    [Fact]
    public void MessageActionPolicy_HasNoSecondRecallWindow()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Timeline", "MessageActionPolicy.cs"));

        Assert.DoesNotContain("ChannelRecallWindow", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloRecallWindow", text, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(text, Regex.Escape("FromHours(24)")));
        Assert.Contains("AuthorRecallWindow = TimeSpan.FromHours(24)", text, StringComparison.Ordinal);
    }

    private static void AssertContainsAny(string relative, string needle)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
        Assert.True(text.Contains(needle, StringComparison.Ordinal), relative + " must read the table via " + needle);
    }

    private static IEnumerable<string> ScannedFiles()
    {
        string root = RepositoryLayout.Root;
        IEnumerable<string> ui = Directory.EnumerateFiles(Path.Combine(root, "ui"), "*.*", SearchOption.AllDirectories)
            .Where(static f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal));
        IEnumerable<string> shell = Directory.EnumerateFiles(Path.Combine(root, "app", "Nx.Shell"), "*.cs", SearchOption.AllDirectories);
        return ui.Concat(shell).Where(static f => !IsBuildOutput(f));
    }

    private static bool IsBuildOutput(string path)
    {
        string[] parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("obj", StringComparer.Ordinal) || parts.Contains("bin", StringComparer.Ordinal);
    }

    private static string Relative(string file)
        => Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');

    [GeneratedRegex(@"\bChannelKind\.(ZaloPersonal|FacebookPage)\b|\bExternalChannelKind\b|FacebookMessenger")]
    private static partial Regex PlatformName();

    [GeneratedRegex(@"ExternalChannel\s+switch")]
    private static partial Regex ExternalChannelSwitch();

    [GeneratedRegex(@"\bkind\s+switch")]
    private static partial Regex KindSwitch();
}
