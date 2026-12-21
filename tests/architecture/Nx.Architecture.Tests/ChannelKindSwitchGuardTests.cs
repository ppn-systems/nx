// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps platform differences in the capability table: Domain and Application never branch on <see cref="ChannelKind"/>.</summary>
public sealed class ChannelKindSwitchGuardTests
{
    // Provider-specific services allowed to compare kinds, each with the reason.
    private static readonly string[] s_allowList =
    [
        // The Facebook Page onboarding service is provider-specific by design.
        "server/Nx.Application/Omnichannel/Accounts/FacebookPageAccountService.cs",
    ];

    [Fact]
    public void DomainAndApplication_DoNotBranchOnChannelKind_OutsideTheAllowList()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("server/Nx.Domain", "server/Nx.Application");
        AssertScannedChannelKind(files);
        string[] offenders = [.. files
            .Where(static f => !s_allowList.Contains(ChannelKindUsageScanner.Relative(f), StringComparer.Ordinal))
            .Where(static f => ChannelKindUsageScanner.HasComparison(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyTheCapabilityTable_NamesKindsAsLookupKeys_InContracts()
    {
        string[] contractFiles = ChannelKindUsageScanner.EnumerateSourceFiles("contracts/Nx.Contracts.Omnichannel");
        Assert.NotEmpty(contractFiles);
        string[] offenders = [.. contractFiles
            .Where(static f => File.ReadAllText(f).Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                || File.ReadAllText(f).Contains("ChannelKind.FacebookPage", StringComparison.Ordinal))
            .Select(ChannelKindUsageScanner.Relative)
            .Where(static r => !r.EndsWith("Capabilities/ChannelCapabilitiesTable.cs", StringComparison.Ordinal)
                && !r.EndsWith("Accounts/ChannelKind.cs", StringComparison.Ordinal))];

        Assert.Empty(offenders);
    }

    [Fact]
    public void CapabilityPolicies_AreFreeOfAsyncAndIo()
    {
        string[] files =
        [
            Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "OutboundRecallPolicy.cs"),
            Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Omnichannel", "OutboundContentPolicy.cs"),
            .. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "contracts", "Nx.Contracts.Omnichannel", "Capabilities"), "*.cs"),
        ];

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string forbidden in new[] { "Task", "async ", "await ", "System.IO", "ILogger", "TimeProvider" })
            {
                Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void AddingAPlatform_NeedsOnlyATableRow()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            // Equality is by kind alone, so a missing row is detected by the empty Unsupported shape instead.
            ChannelCapabilities row = ChannelCapabilitiesTable.For(kind);
            bool isEmpty = row.Recall is null && row.MaxTextChars is null && row.Attachments.Count == 0 && row.Linking == AccountLinking.None;
            Assert.False(isEmpty, $"{kind} has no capability table row.");
        }
    }

    [Fact]
    public void HostAndHandlers_DoNotBranchOnChannelKind()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("server/Nx.Host", "server/Nx.Handlers");
        AssertScannedChannelKind(files);
        string[] offenders = [.. files
            .Where(static f => ChannelKindUsageScanner.HasComparison(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void HostNamesPlatformKinds_OnlyInThePerPlatformHandlerClasses()
    {
        string[] hostFiles = ChannelKindUsageScanner.EnumerateSourceFiles("server/Nx.Host");
        Assert.NotEmpty(hostFiles);
        string[] actual = [.. hostFiles
            .Where(static f => File.ReadAllText(f).Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                || File.ReadAllText(f).Contains("ChannelKind.FacebookPage", StringComparison.Ordinal))
            .Select(ChannelKindUsageScanner.Relative)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "server/Nx.Host/Omnichannel/MessengerInboundHandler.cs",
                "server/Nx.Host/Omnichannel/ZaloInboundHandler.cs",
            ],
            actual);
    }

    [Fact]
    public void InboundEventProcessorAndRelay_NamePlatformsNowhere()
    {
        foreach (string name in new[] { "InboundEventProcessor.cs", "OmnichannelEventRelay.cs" })
        {
            string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Host", "Omnichannel", name));
            foreach (string word in new[] { "ZaloInboundHandler", "MessengerInboundHandler", "ChannelKind.ZaloPersonal", "ChannelKind.FacebookPage" })
            {
                Assert.DoesNotContain(word, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ConnectorCommandKind_KeepsNumbers_AndHasNoPlatformNames()
    {
        Assert.Equal(1, (short)ConnectorCommandKind.BeginLogin);
        Assert.Equal(2, (short)ConnectorCommandKind.CancelLogin);
        Assert.Equal(3, (short)ConnectorCommandKind.DisconnectAccount);
        Assert.Equal(4, (short)ConnectorCommandKind.ReconnectAccount);
        Assert.Equal(11, (short)ConnectorCommandKind.Seen);
        Assert.Equal(12, (short)ConnectorCommandKind.Recall);
        foreach (string name in Enum.GetNames<ConnectorCommandKind>())
        {
            foreach (string platform in new[] { "Qr", "Zalo", "Facebook", "Messenger" })
            {
                Assert.DoesNotContain(platform, name, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void AllowList_EntriesAreLive()
    {
        foreach (string entry in s_allowList)
        {
            string path = Path.Combine(RepositoryLayout.Root, entry);
            Assert.True(File.Exists(path), entry + " no longer exists; remove the stale allow-list entry.");
            Assert.True(
                ChannelKindUsageScanner.HasComparison(File.ReadAllText(path)),
                entry + " no longer compares a ChannelKind; remove the stale allow-list entry.");
        }
    }

    [Fact]
    public void ChannelAccountService_NamesNoPlatformKind()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Accounts", "ChannelAccountService.cs"));

        Assert.DoesNotContain("ChannelKind.ZaloPersonal", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ChannelKind.FacebookPage", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("if (kind == ChannelKind.ZaloPersonal) {}")]
    [InlineData("if (kind != ChannelKind.FacebookPage) {}")]
    [InlineData("kind.Equals(ChannelKind.ZaloPersonal)")]
    [InlineData("ChannelKind.ZaloPersonal.Equals(kind)")]
    [InlineData("bool b = kind is ChannelKind.ZaloPersonal;")]
    [InlineData("bool b = kind is not ChannelKind.ZaloPersonal;")]
    [InlineData("bool b = kind is ChannelKind.ZaloPersonal or ChannelKind.FacebookPage;")]
    [InlineData("bool b = kind is (ChannelKind.ZaloPersonal or ChannelKind.FacebookPage);")]
    [InlineData("bool b = kind >= ChannelKind.FacebookPage;")]
    [InlineData("bool b = kind < ChannelKind.FacebookPage;")]
    [InlineData("int n = flag ? 1 : 2; ChannelKind k = flag ? ChannelKind.ZaloPersonal : other;")]
    [InlineData("ChannelKind k = flag ? other : ChannelKind.ZaloPersonal;")]
    [InlineData("switch (kind) { case ChannelKind.ZaloPersonal: break; }")]
    [InlineData("x = kind switch { ChannelKind.ZaloPersonal => 1, _ => 0 };")]
    [InlineData("if (row is { Kind: ChannelKind.ZaloPersonal }) {}")]
    [InlineData("if (row is { ExternalChannel: ChannelKind.FacebookPage }) {}")]
    [InlineData("if (row is { Id: 1, Kind: ChannelKind.ZaloPersonal }) {}")]
    [InlineData("bool b = x == (short)ChannelKind.FacebookPage;")]
    [InlineData("bool b = (byte)kind != (byte)ChannelKind.ZaloPersonal;")]
    [InlineData("bool b = Equals(kind, ChannelKind.ZaloPersonal);")]
    [InlineData("bool b = object.Equals(kind, ChannelKind.ZaloPersonal);")]
    [InlineData("bool b = kinds.Contains(ChannelKind.FacebookPage);")]
    [InlineData("int i = Array.IndexOf(kinds, ChannelKind.FacebookPage);")]
    [InlineData("ChannelKind k = flag\n    ? other\n    : ChannelKind.ZaloPersonal;")]
    [InlineData("return flag\n    ? ChannelKind.ZaloPersonal\n    : ChannelKind.FacebookPage;")]
    [InlineData("Foo(first,\n    flag\n    ? other\n    : ChannelKind.FacebookPage);")]
    [InlineData("ChannelKind k = flag ? \"(\" : ChannelKind.ZaloPersonal;")]
    [InlineData("ChannelKind k = flag ? \"a,b\" : ChannelKind.ZaloPersonal;")]
    [InlineData("ChannelKind k = flag\n    ? other // pick, one; maybe (\n    : ChannelKind.ZaloPersonal;")]
    public void ChannelKindUsageScanner_DetectsEveryComparisonShape(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.True(ChannelKindUsageScanner.HasComparison(fixture), fixture);
    }

    [Theory]
    [InlineData("Kind = ChannelKind.ZaloPersonal,")]
    [InlineData("public ChannelKind ChannelKind { get; init; } = ChannelKind.ZaloPersonal;")]
    [InlineData("public override ChannelKind Kind => ChannelKind.ZaloPersonal;")]
    [InlineData("Foo(kind: ChannelKind.FacebookPage);")]
    [InlineData("Add(registry, (short)ChannelKind.FacebookPage);")]
    [InlineData("new ChannelPresentation(ChannelKind.ZaloPersonal, \"k\")")]
    [InlineData("// ChannelKind")]
    [InlineData("Foo(\"a:b\", kind: ChannelKind.FacebookPage);")]
    [InlineData("Foo(flag ? 1 : 2, kind: ChannelKind.FacebookPage);")]
    [InlineData("Foo(\n    first: 1,\n    kind: ChannelKind.FacebookPage);")]
    [InlineData("ChannelKind? k = null;\nBar(kind: ChannelKind.ZaloPersonal);")]
    public void ChannelKindUsageScanner_IgnoresPlainAssignments(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.False(ChannelKindUsageScanner.HasComparison(fixture), fixture);
    }

    [Theory]
    [InlineData("using static Nx.Contracts.Omnichannel.ChannelKind;", true)]
    [InlineData("using Kind = Nx.Contracts.Omnichannel.ChannelKind;", true)]
    [InlineData("using Nx.Contracts.Omnichannel;", false)]
    public void ChannelKindUsageScanner_DetectsMemberImports(string fixture, bool expected)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.Equal(expected, ChannelKindUsageScanner.HasMemberImport(fixture));
    }

    private static void AssertScannedChannelKind(string[] files)
    {
        Assert.NotEmpty(files);
        Assert.Contains(files, static f => File.ReadAllText(f).Contains("ChannelKind", StringComparison.Ordinal));
    }
}
