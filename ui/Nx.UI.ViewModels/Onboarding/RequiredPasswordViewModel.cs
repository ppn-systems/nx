// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Settings;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// The full-window screen of an account with a temporary password: the change of the password and the sign-out, and
/// nothing else.
/// </summary>
public sealed partial class RequiredPasswordViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private IWorkspaceSession? _session;

    /// <summary>Initializes a new <see cref="RequiredPasswordViewModel"/>.</summary>
    /// <param name="localization">Localized strings.</param>
    public RequiredPasswordViewModel(LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _loc = localization;
        this.Form = new PasswordChangeViewModel(localization, this.ChangeAsync) { RefusesCurrentPassword = true };
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>The form of the new password.</summary>
    public PasswordChangeViewModel Form { get; }

    /// <summary>Whether the screen is up.</summary>
    [ObservableProperty]
    public partial bool IsBlocking { get; private set; }

    /// <summary>The organization and e-mail of the held account.</summary>
    [ObservableProperty]
    public partial string AccountText { get; private set; } = string.Empty;

    /// <summary>Invoked when the member chooses to sign out instead.</summary>
    internal Action? SignOutRequested { get; set; }

    internal void Show(IWorkspaceSession session)
    {
        this.Form.Reset();
        _session = session;
        this.AccountText = $"{session.Account.OrganizationName} · {session.Account.Email}";
        this.IsBlocking = true;
    }

    internal void Hide()
    {
        this.IsBlocking = false;
        _session = null;
        this.AccountText = string.Empty;
        this.Form.Reset();
    }

    private async Task<(OpStatus Status, int MinPasswordLength)> ChangeAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions)
    {
        if (_session is not { } session)
        {
            return (OpStatus.Unauthorized, 0);
        }

        try
        {
            (OpStatus status, int minPasswordLength) =
                await session.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions).ConfigureAwait(true);

            // This screen covers the rate-limit banner, so the form has to say that the change failed.
            return status == OpStatus.RateLimited ? (OpStatus.Unavailable, 0) : (status, minPasswordLength);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No connection, or a refused request: the form says the change failed and stays.
            return (OpStatus.Unavailable, 0);
        }
    }

    [RelayCommand]
    private void SignOut() => this.SignOutRequested?.Invoke();
}
