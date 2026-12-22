// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Identity.Units.C2S;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Ties the wire-level cap on <c>SetOrganizationUnitMembers</c> to the domain cap (layering forbids sharing one constant).</summary>
public sealed class OrganizationUnitLimitsTests
{
    [Fact]
    public void WireCap_EqualsDomainCap()
        => Assert.Equal(OrganizationUnitRules.MaxAssignedMembers, SetOrganizationUnitMembers.MaxMemberIds);
}
