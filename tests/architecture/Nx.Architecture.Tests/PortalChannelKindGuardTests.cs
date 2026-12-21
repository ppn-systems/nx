// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

public sealed class PortalChannelKindGuardTests
{
    private const string PresentationTable = "wasm/Nx.Web.ViewModels/Screens/ChannelPresentationTable.cs";

    private static string[] Files() => ChannelKindUsageScanner.EnumeratePortalFiles();

    [Fact]
    public void Portal_DoesNotBranchOnChannelKind_OutsideThePresentationTable()
    {
        string[] files = Files();
        string[] relative = [.. files.Select(ChannelKindUsageScanner.Relative)];

        Assert.NotEmpty(files);
        Assert.Contains("wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs", relative);
        Assert.Contains("wasm/Nx.Web/Pages/Channels.razor", relative);
        Assert.Contains(relative, static r => r.EndsWith("FacebookPageDialog.razor", StringComparison.Ordinal));

        string[] offenders = [.. files
            .Where(f => ChannelKindUsageScanner.Relative(f) != PresentationTable)
            .Where(f => ChannelKindUsageScanner.HasComparison(File.ReadAllText(f)))
            .Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Portal_NamesNoPlatformMember_OutsideThePresentationTable()
    {
        string[] offenders = [.. Files()
            .Where(f => ChannelKindUsageScanner.Relative(f) != PresentationTable)
            .Where(f =>
            {
                string text = File.ReadAllText(f);
                return text.Contains("ChannelKind.ZaloPersonal", StringComparison.Ordinal)
                    || text.Contains("ChannelKind.FacebookPage", StringComparison.Ordinal);
            })
            .Select(ChannelKindUsageScanner.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void AllowList_EntryIsLive()
    {
        string path = Path.Combine(RepositoryLayout.Root, PresentationTable);

        Assert.True(File.Exists(path));
        string text = File.ReadAllText(path);
        Assert.Contains("ChannelKind.ZaloPersonal", text, StringComparison.Ordinal);
        Assert.Contains("ChannelKind.FacebookPage", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PresentationTable_CoversEveryCapabilityRow()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, PresentationTable));

        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            Assert.Contains("ChannelKind." + kind, text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("@(row.Kind == ChannelKind.FacebookPage ? L[\"a\"] : L[\"b\"])")]
    [InlineData("@if (row.Kind != ChannelKind.ZaloPersonal && x)")]
    [InlineData("@if (pending.Kind is ChannelKind.FacebookPage)")]
    [InlineData("@switch (row.Kind) { case ChannelKind.ZaloPersonal: break; }")]
    public void Scanner_DetectsRazorShapes(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.True(ChannelKindUsageScanner.HasComparison(fixture));
    }

    [Theory]
    [InlineData("@if ((short)row.Kind == (short)ChannelKind.FacebookPage)")]
    [InlineData("@if (kinds.Contains(ChannelKind.ZaloPersonal))")]
    public void Scanner_DetectsCastAndArgumentShapes_InRazor(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.True(ChannelKindUsageScanner.HasComparison(fixture), fixture);
    }

    [Theory]
    [InlineData("@using Nx.Contracts.Omnichannel")]
    [InlineData("@L[ChannelPresentationTable.For(row.Kind).KindLabelKey]")]
    [InlineData("new ChannelPresentation(ChannelKind.ZaloPersonal, \"k\")")]
    public void Scanner_IgnoresRazorNonComparisons(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        Assert.False(ChannelKindUsageScanner.HasComparison(fixture));
    }
}
