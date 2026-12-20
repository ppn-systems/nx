// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards keeping the portal list screens off per-render folding, sorting and scanning.</summary>
public sealed partial class PortalRenderPathStructureTests
{
    [GeneratedRegex(@"\b_members\s*=\s*")]
    private static partial Regex MembersAssignment();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void MembersScreen_FoldsQueryOnceAndCachesFoldedRows()
    {
        string text = Read("wasm/Nx.Web.ViewModels/Screens/MembersScreen.cs");

        Assert.Contains("VietnameseText.FoldQuery(", text, StringComparison.Ordinal);
        Assert.Contains("ContainsPrefolded(", text, StringComparison.Ordinal);
        Assert.Contains("SetMembers(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainsFolded(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("_members.Count(", text, StringComparison.Ordinal);
        Assert.Equal(2, MembersAssignment().Count(text));
    }

    [Fact]
    public void OrganizationUnitsScreen_UnitsGetterDoesNotSortOrFold()
    {
        string text = Read("wasm/Nx.Web.ViewModels/Screens/OrganizationUnitsScreen.cs");
        Assert.Contains("Rebuild()", text, StringComparison.Ordinal);

        int start = text.IndexOf("IReadOnlyList<OrganizationUnitRow> Units", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = text.IndexOf("/// <summary>", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = text[start..end];

        foreach (string forbidden in new[] { "Sort(", "Fold(", "FindAll(" })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void VietnameseText_ExposesPrefoldedHelpers()
    {
        string text = Read("wasm/Nx.Web.ViewModels/Text/VietnameseText.cs");

        Assert.Contains("public static string FoldQuery", text, StringComparison.Ordinal);
        Assert.Contains("public static bool ContainsPrefolded", text, StringComparison.Ordinal);
    }

    [Fact]
    public void UnitMembersScreen_DoesNotFoldOrSortPerAccess()
    {
        string text = Read("wasm/Nx.Web.ViewModels/Screens/OrganizationUnitMembersScreen.cs");
        Assert.Contains("FoldQuery(", text, StringComparison.Ordinal);
        Assert.Contains("ContainsPrefolded(", text, StringComparison.Ordinal);

        int getters = text.IndexOf("IReadOnlyList<MemberRow> Assigned", StringComparison.Ordinal);
        int getterEnd = text.IndexOf("/// <summary>Loads", getters, StringComparison.Ordinal);
        int rebuild = text.IndexOf("private void Rebuild()", StringComparison.Ordinal);
        Assert.True(getters >= 0 && getterEnd > getters && rebuild >= 0);

        foreach (string body in new[] { text[getters..getterEnd], text[rebuild..] })
        {
            foreach (string forbidden in new[] { "Fold(", "Sort(", "OrderBy(", "ContainsFolded(", "Where(" })
            {
                Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ChannelManagerPicker_RefilterUsesPrefoldedHelpers()
    {
        string text = Read("wasm/Nx.Web.ViewModels/Screens/ChannelManagerPicker.cs");

        Assert.Contains("FoldQuery(", text, StringComparison.Ordinal);
        Assert.Contains("ContainsPrefolded(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainsFolded(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void VietnameseText_HasNoUnusedContainsFolded()
        => Assert.DoesNotContain("ContainsFolded(", Read("wasm/Nx.Web.ViewModels/Text/VietnameseText.cs"), StringComparison.Ordinal);

    [Fact]
    public void DataRequestsPage_PollRefreshesWithoutReloadingNames()
    {
        string text = Read("wasm/Nx.Web/Pages/DataRequests.razor");
        int poll = text.IndexOf("private async Task PollAsync", StringComparison.Ordinal);
        Assert.True(poll >= 0);
        string body = text[poll..];

        Assert.Contains("RefreshAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("LoadAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void PermissionSet_HasNoUnreferencedIsEmpty()
        => Assert.DoesNotContain("IsEmpty", Read("wasm/Nx.Web.ViewModels/Session/PermissionSet.cs"), StringComparison.Ordinal);
}
