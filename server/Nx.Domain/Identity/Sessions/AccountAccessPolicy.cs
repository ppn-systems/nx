// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identity.Organizations;

namespace Nx.Domain.Identity.Sessions;

/// <summary>
/// Pure domain policy deciding which organization and member states may authenticate or act as themselves.
/// Sign-in and session resume are deliberately asymmetric: an <see cref="MemberStatus.Invited"/> member may sign in
/// (which activates the account) but may not resume a session.
/// </summary>
public static class AccountAccessPolicy
{
    /// <summary>Decides whether a member whose password is already proven may sign in.</summary>
    /// <param name="organizationStatus">Lifecycle state of the member's organization.</param>
    /// <param name="memberStatus">Lifecycle state of the member account.</param>
    /// <returns><see cref="IdentityAuthFailure.None"/> when sign-in is allowed, otherwise the typed failure.</returns>
    public static IdentityAuthFailure EvaluateSignIn(OrganizationStatus organizationStatus, MemberStatus memberStatus)
    {
        if (organizationStatus == OrganizationStatus.Suspended)
        {
            return IdentityAuthFailure.OrganizationSuspended;
        }

        return memberStatus is MemberStatus.Active or MemberStatus.Invited
            ? IdentityAuthFailure.None
            : IdentityAuthFailure.AccountDisabled;
    }

    /// <summary>Decides whether an existing device session may be resumed.</summary>
    /// <param name="organizationStatus">Lifecycle state of the member's organization.</param>
    /// <param name="memberStatus">Lifecycle state of the member account.</param>
    /// <returns><see cref="IdentityAuthFailure.None"/> when resume is allowed, otherwise the typed failure.</returns>
    public static IdentityAuthFailure EvaluateSessionResume(OrganizationStatus organizationStatus, MemberStatus memberStatus)
    {
        if (organizationStatus == OrganizationStatus.Suspended)
        {
            return IdentityAuthFailure.OrganizationSuspended;
        }

        return memberStatus == MemberStatus.Active
            ? IdentityAuthFailure.None
            : IdentityAuthFailure.AccountDisabled;
    }

    /// <summary>Returns whether a successful sign-in must activate the member.</summary>
    /// <param name="memberStatus">Lifecycle state of the member account.</param>
    /// <returns><see langword="true"/> only for an invited member.</returns>
    public static bool RequiresActivationOnSignIn(MemberStatus memberStatus)
        => memberStatus == MemberStatus.Invited;

    /// <summary>Returns whether the member may perform self-service writes (password change, profile update).</summary>
    /// <param name="memberStatus">Lifecycle state of the member account.</param>
    /// <returns><see langword="true"/> only for an active member.</returns>
    public static bool CanActAsSelf(MemberStatus memberStatus)
        => memberStatus == MemberStatus.Active;
}
