// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Settings;

/// <summary>What the app says when the server refuses a new password as too short.</summary>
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
}
