// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the forced change-password form shown when the temporary password must be replaced.
/// </summary>
public sealed class ChangePasswordScreen
{
    private readonly AdminSession _session;

    /// <summary>Initializes the screen.</summary>
    public ChangePasswordScreen(AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <summary>Gets or sets the current (temporary) password.</summary>
    public string CurrentPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets the new password.</summary>
    public string NewPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets the new password confirmation.</summary>
    public string Confirm { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the length the last refused password needed, or <c>0</c>.</summary>
    public int MinPasswordLength { get; private set; }

    /// <summary>Submits the form.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        if (this.IsBusy)
        {
            return false;
        }

        this.ErrorKey = null;
        if (!string.Equals(this.NewPassword, this.Confirm, StringComparison.Ordinal))
        {
            this.ErrorKey = "ChangePassword_Error_Mismatch";
            this.FieldInError = FormField.Repeat;
            return false;
        }

        if (string.Equals(this.NewPassword, this.CurrentPassword, StringComparison.Ordinal))
        {
            this.ErrorKey = "ChangePassword_Error_Same";
            this.FieldInError = FormField.Password;
            return false;
        }

        this.IsBusy = true;
        string current = this.CurrentPassword;
        string next = this.NewPassword;
        this.CurrentPassword = string.Empty;
        this.NewPassword = string.Empty;
        this.Confirm = string.Empty;
        try
        {
            (OpStatus status, int minPasswordLength) = await _session.ChangePasswordAsync(current, next, ct).ConfigureAwait(false);
            this.MinPasswordLength = minPasswordLength;
            this.ErrorKey = status == OpStatus.Ok ? null
                : minPasswordLength > 0 ? ScreenErrors.PasswordTooShort
                : status == OpStatus.Conflict ? "ChangePassword_Error_Conflict"
                : ScreenErrors.ForStatus(status);
            this.FieldInError = status != OpStatus.Ok && minPasswordLength > 0 ? FormField.Password : FormField.None;
            return status == OpStatus.Ok;
        }
        finally
        {
            this.IsBusy = false;
        }
    }
}
