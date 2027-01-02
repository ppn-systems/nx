// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Web.Tests.People;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.Screens;

/// <summary>An empty table says why it is empty: nothing exists yet, or the filters match nothing.</summary>
public sealed class EmptyTextTests
{
    [Fact]
    public async Task Members_SearchAndStatus_SayNothingMatches()
    {
        MembersScreen screen = await new FakeMembers().ScreenAsync().ConfigureAwait(true);

        Assert.Equal("Members_Empty", screen.EmptyKey);
        screen.Query = "  ";
        Assert.Equal("Members_Empty", screen.EmptyKey);
        screen.Query = "zzz";
        Assert.Equal("Members_NoMatch", screen.EmptyKey);
        screen.Query = string.Empty;
        screen.StatusFilter = MemberStatus.Disabled;
        Assert.Equal("Members_NoMatch", screen.EmptyKey);
    }

    [Fact]
    public void Availability_AnyFilter_SaysNobodyMatches()
    {
        using AvailabilityScreen screen = new(static () => null, static () => null, static () => null, static _ => true, static () => Guid.Empty, TimeProvider.System);

        Assert.Equal("Availability_NoAgents", screen.EmptyKey);
        screen.Query = "an";
        Assert.Equal("Availability_Empty", screen.EmptyKey);
        screen.Query = string.Empty;
        screen.ListFilter = Guid.CreateVersion7();
        Assert.Equal("Availability_Empty", screen.EmptyKey);
    }

    [Fact]
    public void Units_AKindFilter_SaysNothingOfThatKind()
    {
        OrganizationUnitsScreen screen = new(static () => null, static _ => true);

        Assert.Equal("Units_Empty", screen.EmptyKey);
        screen.KindFilter = OrganizationUnitKind.Class;
        Assert.Equal("Units_NoMatch", screen.EmptyKey);
    }

    [Fact]
    public void UnitMembers_ASearch_SaysNothingMatches()
    {
        using OrganizationUnitMembersScreen screen = new(Guid.CreateVersion7(), static () => null, static () => null, static _ => true);

        Assert.Equal(("UnitMembers_NoneAssigned", "UnitMembers_NoCandidates"), (screen.AssignedEmptyKey, screen.CandidatesEmptyKey));
        screen.Query = "an";
        screen.PickerQuery = "an";
        Assert.Equal(("Members_NoMatch", "Members_NoMatch"), (screen.AssignedEmptyKey, screen.CandidatesEmptyKey));
    }
}
