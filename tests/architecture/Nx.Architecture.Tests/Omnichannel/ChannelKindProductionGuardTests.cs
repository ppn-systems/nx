// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Keeps every production assembly that could name a platform free of kind branches, kind imports and stray platform literals.</summary>
public sealed class ChannelKindProductionGuardTests
{
    private static readonly string[] s_comparisonRoots =
    [
        "server/Nx.Infrastructure",
        "ui/Nx.Releases",
        "ui/Nx.UI.Core",
        "ui/Nx.UI.ViewModels",
        "socket/Nx.Socket",
        "socket/Nx.Socket.Sessions",
        "app/Nx.Shell",
    ];

    private static readonly string[] s_importRoots =
    [
        .. s_comparisonRoots,
        "server/Nx.Domain",
        "server/Nx.Application",
        "server/Nx.Host",
        "server/Nx.Handlers",
    ];

    private static readonly string[] s_serverRoots =
    [
        "server/Nx.Abstractions",
        "server/Nx.Domain",
        "server/Nx.Application",
        "server/Nx.Infrastructure",
        "server/Nx.Handlers",
        "server/Nx.Host",
    ];

    [Fact]
    public void ProductionAssemblies_DoNotBranchOnChannelKind()
    {
        string[] offenders = [];
        foreach (string root in s_comparisonRoots)
        {
            string[] files = ChannelKindUsageScanner.EnumerateSourceFiles(root);
            Assert.NotEmpty(files);
            offenders = [.. offenders, .. Offenders(files)];
        }

        string[] portal = ChannelKindUsageScanner.EnumeratePortalFiles();
        // A scan that stopped reading the pages or the view models would pass without looking at them.
        string[] relative = [.. portal.Select(ChannelKindUsageScanner.Relative)];
        Assert.Contains("wasm/Nx.Web.ViewModels/Screens/Omnichannel/ChannelAccountsScreen.cs", relative);
        Assert.Contains("wasm/Nx.Web/Pages/Omnichannel/Channels.razor", relative);
        offenders = [.. offenders, .. Offenders(portal)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoProductionFile_ImportsChannelKindMembers()
    {
        foreach (string root in s_importRoots)
        {
            string[] files = ChannelKindUsageScanner.EnumerateSourceFiles(root);
            Assert.NotEmpty(files);
            string[] offenders = [.. files
                .Where(static f => ChannelKindUsageScanner.HasMemberImport(File.ReadAllText(f)))
                .Select(ChannelKindUsageScanner.Relative)];

            Assert.Empty(offenders);
        }
    }

    [Fact]
    public void ServerAssemblies_NameNoPlatformMember()
    {
        foreach (string root in s_serverRoots)
        {
            string[] files = ChannelKindUsageScanner.EnumerateSourceFiles(root);
            Assert.NotEmpty(files);
            string[] offenders = [.. files
                .Where(static f => NamesAPlatform(File.ReadAllText(f)))
                .Select(ChannelKindUsageScanner.Relative)];

            Assert.Empty(offenders);
        }
    }

    [Fact]
    public void Portal_NamesNoPlatformMember_OutsideThePresentationTable()
    {
        string[] offenders = [.. ChannelKindUsageScanner.EnumeratePortalFiles()
            .Select(static f => (Path: f, Relative: ChannelKindUsageScanner.Relative(f)))
            .Where(static f => f.Relative != "wasm/Nx.Web.ViewModels/Screens/Omnichannel/ChannelPresentationTable.cs")
            .Where(static f =>
            {
                string text = File.ReadAllText(f.Path);
                return text.Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                    || text.Contains("ChannelKind.FacebookPage", StringComparison.Ordinal);
            })
            .Select(static f => f.Relative)];

        Assert.Empty(offenders);
    }

    private static string[] Offenders(string[] files)
        => [.. files
            .Where(static f => ChannelKindUsageScanner.HasComparison(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

    private static bool NamesAPlatform(string text)
        => Enum.GetNames<ChannelKind>().Any(name => text.Contains("ChannelKind." + name, StringComparison.Ordinal));
}
