// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// ViewModel for the Change Password card in Account &amp; Security: form state, validation and submit feedback.
/// </summary>
public sealed partial class PasswordChangeViewModel : ObservableObject
{
    private const int ShortestMinPasswordLength = 8;

    private readonly LocalizationService _loc;
    private readonly Func<string, string, bool, Task<(OpStatus Status, int MinPasswordLength)>>? _onChangePasswordRequested;

    /// <summary>Initializes a new <see cref="PasswordChangeViewModel"/>.</summary>
    public PasswordChangeViewModel(
        LocalizationService localization,
        Func<string, string, bool, Task<(OpStatus Status, int MinPasswordLength)>>? onChangePasswordRequested)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _loc = localization;
        _onChangePasswordRequested = onChangePasswordRequested;
    }

    /// <summary>
    /// Refuses the current password as the new one, and says so: a temporary password has to be replaced.
    /// </summary>
    public bool RefusesCurrentPassword { get; init; }

    /// <summary>Current password input in the Change Password card.</summary>
    [ObservableProperty]
    public partial string CurrentPasswordInput { get; set; } = string.Empty;

    /// <summary>New password input in the Change Password card.</summary>
    [ObservableProperty]
    public partial string NewPasswordInput { get; set; } = string.Empty;

    /// <summary>Confirmation password input in the Change Password card.</summary>
    [ObservableProperty]
    public partial string ConfirmNewPasswordInput { get; set; } = string.Empty;

    /// <summary>Whether changing the password should also revoke other active device sessions.</summary>
    [ObservableProperty]
    public partial bool RevokeOtherSessionsOnPasswordChange { get; set; } = true;

    /// <summary>Localized validation or server feedback message for password changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordChangeFeedback))]
    public partial string PasswordChangeFeedback { get; set; } = string.Empty;

    /// <summary>True when the most recent password change succeeded.</summary>
    [ObservableProperty]
    public partial bool IsPasswordChangeSucceeded { get; set; }

    /// <summary>True when <see cref="PasswordChangeFeedback"/> has text to display.</summary>
    public bool HasPasswordChangeFeedback => !string.IsNullOrEmpty(this.PasswordChangeFeedback);

    /// <summary>Clears the inputs and feedback of the form.</summary>
    public void Reset()
    {
        this.CurrentPasswordInput = string.Empty;
        this.NewPasswordInput = string.Empty;
        this.ConfirmNewPasswordInput = string.Empty;
        this.PasswordChangeFeedback = string.Empty;
        this.IsPasswordChangeSucceeded = false;
    }

    private string MinLengthError(int length)
        => string.Format(CultureInfo.CurrentCulture, _loc.Get("SettingsPasswordMinLengthError"), length);

    /// <summary>Validates and submits a self-service password change for the active account.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ChangePasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(this.CurrentPasswordInput)
            || string.IsNullOrWhiteSpace(this.NewPasswordInput)
            || string.IsNullOrWhiteSpace(this.ConfirmNewPasswordInput))
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordRequiredError");
            return;
        }

        // The shortest length any organization allows; the server answers with the organization's own length.
        if (this.NewPasswordInput.Length < ShortestMinPasswordLength)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = this.MinLengthError(ShortestMinPasswordLength);
            return;
        }

        if (!string.Equals(this.NewPasswordInput, this.ConfirmNewPasswordInput, StringComparison.Ordinal))
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordMismatchError");
            return;
        }

        if (this.RefusesCurrentPassword
            && string.Equals(this.NewPasswordInput, this.CurrentPasswordInput, StringComparison.Ordinal))
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("RequiredPasswordSameError");
            return;
        }

        if (_onChangePasswordRequested is null)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordChangeFailedError");
            return;
        }

        (OpStatus status, int minPasswordLength) = await _onChangePasswordRequested(
            this.CurrentPasswordInput,
            this.NewPasswordInput,
            this.RevokeOtherSessionsOnPasswordChange).ConfigureAwait(true);

        // The rate-limit banner says it; the form stays as it was. The screen of a temporary password (the one that
        // refuses the current password) covers that banner, so there the form says the change failed.
        if (status == OpStatus.RateLimited && !this.RefusesCurrentPassword)
        {
            return;
        }

        if (status == OpStatus.Ok)
        {
            this.CurrentPasswordInput = string.Empty;
            this.NewPasswordInput = string.Empty;
            this.ConfirmNewPasswordInput = string.Empty;
            this.IsPasswordChangeSucceeded = true;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordChangeSuccess");
        }
        else if (status == OpStatus.Forbidden)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordWrongCurrentError");
        }
        else if (status == OpStatus.Invalid && minPasswordLength > 0)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = this.MinLengthError(minPasswordLength);
        }
        else
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordChangeFailedError");
        }
    }
}
