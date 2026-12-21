// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps every production assembly that could name a platform free of kind branches, kind imports and stray platform literals.</summary>
public sealed class ChannelKindProductionGuardTests
{
    private const string ZaloLiteral = "ChannelKind.ZaloPersonal";
    private const string FacebookLiteral = "ChannelKind.FacebookPage";

    private static readonly string[] s_comparisonRoots =
    [
        "server/Nx.Infrastructure",
        "ui/Nx.UI.Core",
        "ui/Nx.UI.ViewModels",
        "client/Nx.Socket",
        "client/Nx.Client.Sessions",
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

    private static readonly string[] s_literalRoots =
    [
        "server/Nx.Domain",
        "server/Nx.Application",
        "server/Nx.Infrastructure",
        "server/Nx.Handlers",
    ];

    // Files allowed to compare a kind, each with the reason.
    private static readonly string[] s_comparisonAllowList =
    [
        // The two icon-identity flags (ActiveRoomHasZaloIdentity / ActiveRoomHasFacebookIdentity); same follow-up debt as ClientChannelKindGuardTests.
        "ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs",
    ];

    // Server files allowed to name a platform member, each with the reason.
    private static readonly string[] s_literalAllowList =
    [
        // Provider-specific Facebook Page onboarding.
        "server/Nx.Application/Omnichannel/Accounts/FacebookPageAccountService.cs",

        // Facebook-only ConnectFacebookPageAsync.
        "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresChannelAccountStore.cs",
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
        Assert.NotEmpty(portal);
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
    public void ServerAssemblies_NameAPlatformMember_OnlyInTheListedFiles()
    {
        string[] actual = [];
        foreach (string root in s_literalRoots)
        {
            string[] files = ChannelKindUsageScanner.EnumerateSourceFiles(root);
            Assert.NotEmpty(files);
            actual = [.. actual, .. files
                .Where(static f => NamesAPlatform(File.ReadAllText(f)))
                .Select(ChannelKindUsageScanner.Relative)];
        }

        Assert.Equal(
            [.. s_literalAllowList.OrderBy(static p => p, StringComparer.Ordinal)],
            [.. actual.OrderBy(static p => p, StringComparer.Ordinal)]);
    }

    [Fact]
    public void InboundEventRecord_ChannelKind_IsRequiredWithNoDefault()
    {
        System.Reflection.PropertyInfo property = typeof(InboundEventRecord).GetProperty(nameof(InboundEventRecord.ChannelKind))!;
        Assert.Equal(typeof(ChannelKind), property.PropertyType);
        Assert.True(property.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute), inherit: false));
        System.Reflection.ConstructorInfo[] constructors = typeof(InboundEventRecord).GetConstructors();
        Assert.NotEmpty(constructors);
        Assert.All(constructors, static c => Assert.True(c.IsDefined(typeof(System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute), inherit: false)));

        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "InboundEventRecord.cs"));
        Assert.DoesNotMatch(@"ChannelKind\s*\{\s*get;\s*init;\s*\}\s*=", source);
    }

    [Fact]
    public void ConversationChannelKind_IsDerivedFromTheChannelAccount()
    {
        foreach (string sql in new[] { "OmnichannelSql.cs", "InboxQuerySql.cs" })
        {
            string text = ReadInfrastructure(sql);
            Assert.Contains("JOIN omni_channel_account AS a", text, StringComparison.Ordinal);
            Assert.Contains("a.channel_kind", text, StringComparison.Ordinal);
        }

        Assert.Contains("ChannelKind = (ChannelKind)(byte)reader.GetInt16(28)", ReadInfrastructure("OmnichannelDataReaderMapper.cs"), StringComparison.Ordinal);
        Assert.Contains(
            "Channel = summary.ChannelKind",
            File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Internal", "OmnichannelWireMapper.cs")),
            StringComparison.Ordinal);
        Assert.Equal(typeof(ChannelKind), typeof(ConversationSummary).GetProperty(nameof(ConversationSummary.ChannelKind))!.PropertyType);
    }

    [Fact]
    public void AllowLists_AreLive()
    {
        foreach (string entry in s_comparisonAllowList)
        {
            string path = Path.Combine(RepositoryLayout.Root, entry);
            Assert.True(File.Exists(path), entry);
            Assert.True(ChannelKindUsageScanner.HasComparison(File.ReadAllText(path)), entry);
        }

        foreach (string entry in s_literalAllowList)
        {
            string path = Path.Combine(RepositoryLayout.Root, entry);
            Assert.True(File.Exists(path), entry);
            Assert.True(NamesAPlatform(File.ReadAllText(path)), entry);
        }
    }

    private static string[] Offenders(string[] files)
        => [.. files
            .Where(static f => !s_comparisonAllowList.Contains(ChannelKindUsageScanner.Relative(f), StringComparer.Ordinal))
            .Where(static f => ChannelKindUsageScanner.HasComparison(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

    private static bool NamesAPlatform(string text)
        => text.Contains(ZaloLiteral, StringComparison.Ordinal) || text.Contains(FacebookLiteral, StringComparison.Ordinal);

    private static string ReadInfrastructure(string fileName)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Omnichannel", fileName));
}
