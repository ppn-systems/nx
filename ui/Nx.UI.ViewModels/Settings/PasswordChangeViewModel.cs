// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
    private readonly LocalizationService _loc;
    private readonly Func<string, string, bool, Task<OpStatus>>? _onChangePasswordRequested;

    /// <summary>Initializes a new <see cref="PasswordChangeViewModel"/>.</summary>
    public PasswordChangeViewModel(
        LocalizationService localization,
        Func<string, string, bool, Task<OpStatus>>? onChangePasswordRequested)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _loc = localization;
        _onChangePasswordRequested = onChangePasswordRequested;
    }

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

        if (this.NewPasswordInput.Length < 8)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordMinLengthError");
            return;
        }

        if (!string.Equals(this.NewPasswordInput, this.ConfirmNewPasswordInput, StringComparison.Ordinal))
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordMismatchError");
            return;
        }

        if (_onChangePasswordRequested is null)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordChangeFailedError");
            return;
        }

        OpStatus status = await _onChangePasswordRequested(
            this.CurrentPasswordInput,
            this.NewPasswordInput,
            this.RevokeOtherSessionsOnPasswordChange).ConfigureAwait(true);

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
        else if (status == OpStatus.Invalid)
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordMinLengthError");
        }
        else
        {
            this.IsPasswordChangeSucceeded = false;
            this.PasswordChangeFeedback = _loc.Get("SettingsPasswordChangeFailedError");
        }
    }
}
