// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Pins the full account-access decision table of <see cref="AccountAccessPolicy"/>.</summary>
public sealed class AccountAccessPolicyTests
{
    private static readonly Dictionary<(OrganizationStatus, MemberStatus), IdentityAuthFailure> s_signIn = new()
    {
        [(OrganizationStatus.Active, MemberStatus.Invited)] = IdentityAuthFailure.None,
        [(OrganizationStatus.Active, MemberStatus.Active)] = IdentityAuthFailure.None,
        [(OrganizationStatus.Active, MemberStatus.Disabled)] = IdentityAuthFailure.AccountDisabled,
        [(OrganizationStatus.Suspended, MemberStatus.Invited)] = IdentityAuthFailure.OrganizationSuspended,
        [(OrganizationStatus.Suspended, MemberStatus.Active)] = IdentityAuthFailure.OrganizationSuspended,
        [(OrganizationStatus.Suspended, MemberStatus.Disabled)] = IdentityAuthFailure.OrganizationSuspended,
    };

    private static readonly Dictionary<(OrganizationStatus, MemberStatus), IdentityAuthFailure> s_resume = new()
    {
        [(OrganizationStatus.Active, MemberStatus.Invited)] = IdentityAuthFailure.AccountDisabled,
        [(OrganizationStatus.Active, MemberStatus.Active)] = IdentityAuthFailure.None,
        [(OrganizationStatus.Active, MemberStatus.Disabled)] = IdentityAuthFailure.AccountDisabled,
        [(OrganizationStatus.Suspended, MemberStatus.Invited)] = IdentityAuthFailure.OrganizationSuspended,
        [(OrganizationStatus.Suspended, MemberStatus.Active)] = IdentityAuthFailure.OrganizationSuspended,
        [(OrganizationStatus.Suspended, MemberStatus.Disabled)] = IdentityAuthFailure.OrganizationSuspended,
    };

    public static TheoryData<OrganizationStatus, MemberStatus> AllCombinations()
    {
        TheoryData<OrganizationStatus, MemberStatus> data = [];
        foreach (OrganizationStatus organization in Enum.GetValues<OrganizationStatus>())
        {
            foreach (MemberStatus member in Enum.GetValues<MemberStatus>())
            {
                data.Add(organization, member);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public void EvaluateSignIn_FullDecisionTable(OrganizationStatus organization, MemberStatus member)
    {
        Assert.True(s_signIn.TryGetValue((organization, member), out IdentityAuthFailure expected), "Decision table is missing a combination.");
        Assert.Equal(expected, AccountAccessPolicy.EvaluateSignIn(organization, member));
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public void EvaluateSessionResume_FullDecisionTable(OrganizationStatus organization, MemberStatus member)
    {
        Assert.True(s_resume.TryGetValue((organization, member), out IdentityAuthFailure expected), "Decision table is missing a combination.");
        Assert.Equal(expected, AccountAccessPolicy.EvaluateSessionResume(organization, member));
    }

    [Fact]
    public void EvaluateSignIn_SuspendedOrganizationWinsOverDisabledMember_ReturnsOrganizationSuspended()
    {
        Assert.Equal(
            IdentityAuthFailure.OrganizationSuspended,
            AccountAccessPolicy.EvaluateSignIn(OrganizationStatus.Suspended, MemberStatus.Disabled));
    }

    [Fact]
    public void EvaluateSessionResume_InvitedMember_ReturnsAccountDisabled_ButSignInAllowsIt()
    {
        Assert.Equal(IdentityAuthFailure.AccountDisabled, AccountAccessPolicy.EvaluateSessionResume(OrganizationStatus.Active, MemberStatus.Invited));
        Assert.Equal(IdentityAuthFailure.None, AccountAccessPolicy.EvaluateSignIn(OrganizationStatus.Active, MemberStatus.Invited));
    }

    [Fact]
    public void RequiresActivationOnSignIn_OnlyInvited()
    {
        Assert.Equal(
            [MemberStatus.Invited],
            Enum.GetValues<MemberStatus>().Where(AccountAccessPolicy.RequiresActivationOnSignIn).ToArray());
    }

    [Fact]
    public void CanActAsSelf_OnlyActive()
    {
        Assert.Equal(
            [MemberStatus.Active],
            Enum.GetValues<MemberStatus>().Where(AccountAccessPolicy.CanActAsSelf).ToArray());
    }
}
