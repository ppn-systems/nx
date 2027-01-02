// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Settings;

/// <summary>What the app says when the server refuses a password change.</summary>
public sealed class PasswordChangeViewModelTests
{
    [Fact]
    public async Task ARefusedShortPassword_NamesTheLengthTheOrganizationNeeds()
    {
        LocalizationService localization = new();
        PasswordChangeViewModel viewModel = new(localization, static (_, _, _) => Task.FromResult((OpStatus.Invalid, 14)))
        {
            CurrentPasswordInput = "current-password",
            NewPasswordInput = "ten-chars!",
            ConfirmNewPasswordInput = "ten-chars!",
        };

        await viewModel.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(viewModel.IsPasswordChangeSucceeded);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, localization.Get("SettingsPasswordMinLengthError"), 14),
            viewModel.PasswordChangeFeedback);
    }

    // The rate-limit banner already tells the member.
    [Fact]
    public async Task ARateLimit_LeavesTheFormAsItWas()
    {
        LocalizationService localization = new();
        OpStatus answer = OpStatus.Forbidden;
        PasswordChangeViewModel viewModel = new(localization, (_, _, _) => Task.FromResult((answer, 0)))
        {
            CurrentPasswordInput = "current-password",
            NewPasswordInput = "ten-chars!",
            ConfirmNewPasswordInput = "ten-chars!",
        };
        await viewModel.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
        string shown = viewModel.PasswordChangeFeedback;

        answer = OpStatus.RateLimited;
        await viewModel.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(viewModel.IsPasswordChangeSucceeded);
        Assert.Equal(shown, viewModel.PasswordChangeFeedback);
        Assert.Equal(
            ("current-password", "ten-chars!", "ten-chars!"),
            (viewModel.CurrentPasswordInput, viewModel.NewPasswordInput, viewModel.ConfirmNewPasswordInput));
    }

    // That screen covers the rate-limit banner, so silence would leave the member with no answer at all.
    [Fact]
    public async Task ARateLimitOnTheTemporaryPasswordScreen_SaysTheChangeFailed()
    {
        LocalizationService localization = new();
        PasswordChangeViewModel viewModel = new(localization, static (_, _, _) => Task.FromResult((OpStatus.RateLimited, 0)))
        {
            RefusesCurrentPassword = true,
            CurrentPasswordInput = "current-password",
            NewPasswordInput = "ten-chars!",
            ConfirmNewPasswordInput = "ten-chars!",
        };

        await viewModel.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(viewModel.IsPasswordChangeSucceeded);
        Assert.Equal(localization.Get("SettingsPasswordChangeFailedError"), viewModel.PasswordChangeFeedback);
    }
}
