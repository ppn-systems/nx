// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Fans a changed <see cref="UserPreferences"/> snapshot out to the shell, the sign-in screen and every workspace scope.</summary>
internal sealed class ShellPreferencesApplier
{
    private readonly ChooseServerViewModel _chooseServer;
    private readonly NotificationToastViewModel _toast;
    private readonly WorkspaceScopeRegistry _scopes;
    private readonly Func<WorkspaceViewModel?> _activeWorkspace;
    private readonly Func<ThemePreference> _getTheme;
    private readonly Action<ThemePreference> _setTheme;
    private readonly Action _selfOnlineStatusChanged;
    private readonly SettingsViewModel _settings;
    private bool _wantedStrangerMessages;
    private bool _savingStrangerMessages;

    /// <summary>Initializes a new <see cref="ShellPreferencesApplier"/>.</summary>
    /// <param name="chooseServer">Sign-in screen that receives the remembered account.</param>
    /// <param name="toast">Toast banner hidden when notifications are disabled.</param>
    /// <param name="scopes">Attached workspace scopes that receive the preferences.</param>
    /// <param name="activeWorkspace">Returns the currently active workspace.</param>
    /// <param name="getTheme">Returns the shell's current theme preference.</param>
    /// <param name="setTheme">Sets the shell's theme preference.</param>
    /// <param name="selfOnlineStatusChanged">Raises the shell's self-online-status change notification.</param>
    /// <param name="settings">Settings screen that holds the "messages from strangers" switch.</param>
    public ShellPreferencesApplier(
        ChooseServerViewModel chooseServer,
        NotificationToastViewModel toast,
        WorkspaceScopeRegistry scopes,
        Func<WorkspaceViewModel?> activeWorkspace,
        Func<ThemePreference> getTheme,
        Action<ThemePreference> setTheme,
        Action selfOnlineStatusChanged,
        SettingsViewModel settings)
    {
        _chooseServer = chooseServer;
        _toast = toast;
        _scopes = scopes;
        _activeWorkspace = activeWorkspace;
        _getTheme = getTheme;
        _setTheme = setTheme;
        _selfOnlineStatusChanged = selfOnlineStatusChanged;
        _settings = settings;
        settings.StrangerMessagesChosen += chosen => _ = this.SaveStrangerMessagesAsync(chosen);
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
            _toast.IsVisible = false;
        }

        _selfOnlineStatusChanged();

        if (prefs.RememberLastSignIn)
        {
            if (!string.IsNullOrWhiteSpace(prefs.LastServerHost)
                && string.IsNullOrWhiteSpace(_chooseServer.ServerUrlInput))
            {
                _chooseServer.ApplyRememberedAccount(prefs.LastServerHost, prefs.LastOrganizationSlug, prefs.LastEmail);
            }
        }
        else
        {
            _chooseServer.ClearRememberedAccount();
        }

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.ApplyPreferences(prefs);
        }
    }

    // One call at a time, so an earlier answer never undoes a later choice.
    private async Task SaveStrangerMessagesAsync(bool chosen)
    {
        _wantedStrangerMessages = chosen;
        if (_savingStrangerMessages || _activeWorkspace() is not { } workspace)
        {
            return;
        }

        _savingStrangerMessages = true;
        bool saved = !chosen;
        while (_wantedStrangerMessages != saved)
        {
            bool sent = _wantedStrangerMessages;
            OpStatus status = await SaveCall
                .RunAsync(() => workspace.SetAllowStrangerMessagesPreferenceAsync(sent), OpStatus.Unavailable)
                .ConfigureAwait(true);
            if (status == OpStatus.Ok)
            {
                saved = sent;
            }
            else if (_wantedStrangerMessages == sent)
            {
                _settings.RevertStrangerMessages(saved);
                break;
            }
        }

        _savingStrangerMessages = false;
    }
}
