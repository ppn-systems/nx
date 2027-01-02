// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/login</c> form. The password only lives in <see cref="Password"/> until the request is sent.
/// </summary>
public sealed class LoginScreen
{
    private readonly AdminSession _session;

    /// <summary>Initializes the screen.</summary>
    public LoginScreen(AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        this.OrganizationSlug = session.ConfiguredOrganizationSlug;
    }

    /// <summary>Gets a value indicating whether the form must ask for the organization slug.</summary>
    public bool AsksForOrganization => string.IsNullOrWhiteSpace(_session.ConfiguredOrganizationSlug);

    /// <summary>Gets or sets the organization slug.</summary>
    public string OrganizationSlug { get; set; }

    /// <summary>Gets or sets the email.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the password; cleared right after the request is sent.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether to remember the sign-in on this browser (default on).</summary>
    public bool Remember { get; set; } = true;

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Submits the form.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        if (this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.ErrorKey = null;
        string password = this.Password;
        this.Password = string.Empty;
        try
        {
            SignInResult result = await _session
                .SignInAsync(this.OrganizationSlug.Trim(), this.Email.Trim(), password, this.Remember, ct)
                .ConfigureAwait(false);
            this.ErrorKey = result.Problem switch
            {
                SignInProblem.None => null,
                _ when result.Refusal != OpStatus.Ok => ScreenErrors.ForStatus(result.Refusal),
                // One text for a wrong organization code, email or password: which one it was is never said.
                SignInProblem.Rejected when result.Failure == IdentityAuthFailure.InvalidCredentials => "Login_Error_SignIn",
                SignInProblem.Rejected => ScreenErrors.ForAuthFailure(result.Failure),
                SignInProblem.NoAdminAccess => "Login_Error_NoAdminAccess",
                SignInProblem.Unreachable => "Login_Error_Unreachable",
                SignInProblem.UpdateRequired => "Login_Error_UpdateRequired",
                SignInProblem.ServerBusy => "Login_Error_Generic",
                _ => "Login_Error_Generic",
            };
            return result.IsOk;
        }
        finally
        {
            this.IsBusy = false;
        }
    }
}
