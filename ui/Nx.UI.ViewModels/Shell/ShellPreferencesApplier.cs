// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Releases.Branding;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Shell.Scopes;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Fans a changed <see cref="UserPreferences"/> snapshot out to the shell, the sign-in screen and every workspace scope.</summary>
internal sealed class ShellPreferencesApplier
{
    private readonly ChooseServerViewModel _chooseServer;
    private readonly NotificationToastViewModel _toast;
    private readonly WorkspaceScopeRegistry _scopes;
    private readonly Func<ThemePreference> _getTheme;
    private readonly Action<ThemePreference> _setTheme;
    private readonly SettingsViewModel _settings;
    private StrangerMessagesSetting? _shownStrangerMessages;

    /// <summary>Initializes a new <see cref="ShellPreferencesApplier"/>.</summary>
    /// <param name="chooseServer">Sign-in screen that receives the remembered account.</param>
    /// <param name="toast">Toast banner hidden when notifications are disabled.</param>
    /// <param name="scopes">Attached workspace scopes that receive the preferences.</param>
    /// <param name="getTheme">Returns the shell's current theme preference.</param>
    /// <param name="setTheme">Sets the shell's theme preference.</param>
    /// <param name="settings">Settings screen that holds the "messages from strangers" switch.</param>
    public ShellPreferencesApplier(
        ChooseServerViewModel chooseServer,
        NotificationToastViewModel toast,
        WorkspaceScopeRegistry scopes,
        Func<ThemePreference> getTheme,
        Action<ThemePreference> setTheme,
        SettingsViewModel settings)
    {
        _chooseServer = chooseServer;
        _toast = toast;
        _scopes = scopes;
        _getTheme = getTheme;
        _setTheme = setTheme;
        _settings = settings;
        settings.StrangerMessagesChosen += chosen => _ = _shownStrangerMessages?.ChooseAsync(chosen);
    }

    /// <summary>Applies <paramref name="prefs"/> everywhere it is mirrored.</summary>
    /// <param name="prefs">The preferences that just changed.</param>
    public void Apply(UserPreferences prefs)
    {
        if (_getTheme() != prefs.Theme)
        {
            _setTheme(prefs.Theme);
        }

        if (!prefs.EnableNotifications)
        {
            _toast.HideAllButStanding();
        }

        if (prefs.RememberLastSignIn)
        {
            if (!string.IsNullOrWhiteSpace(prefs.LastServerHost)
                && (string.IsNullOrWhiteSpace(_chooseServer.ServerUrlInput)
                    || string.Equals(_chooseServer.ServerUrlInput, ClientBrand.DefaultServerHost, StringComparison.Ordinal)))
            {
                _chooseServer.ApplyRememberedAccount(prefs.LastServerHost, prefs.LastOrganizationSlug, prefs.LastEmail);
            }
        }
        else if (string.IsNullOrEmpty(_chooseServer.PasswordInput))
        {
            // A password on the screen is being typed: a sign-in that succeeds late records itself and must not erase it.
            _chooseServer.ClearRememberedAccount();
        }

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.ApplyPreferences(prefs);
        }
    }

    /// <summary>Points the "messages from strangers" switch at <paramref name="workspace"/> and reads its server value.</summary>
    /// <param name="workspace">The workspace that became active, or <see langword="null"/> when none is.</param>
    public void ShowStrangerMessages(WorkspaceViewModel? workspace)
    {
        _shownStrangerMessages?.Changed -= this.MirrorStrangerMessages;

        _shownStrangerMessages = workspace?.StrangerMessages;
        _shownStrangerMessages?.Changed += this.MirrorStrangerMessages;

        this.MirrorStrangerMessages();
        _ = _shownStrangerMessages?.LoadAsync();
    }

    private void MirrorStrangerMessages()
        => _settings.ShowStrangerMessages(_shownStrangerMessages?.Value, _shownStrangerMessages?.SaveFailed ?? false);
}
