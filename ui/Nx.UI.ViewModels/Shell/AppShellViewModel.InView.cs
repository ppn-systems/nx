// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Which workspace the member can see: what arrives in any other one is not read.</summary>
public sealed partial class AppShellViewModel
{
    private int _inViewHolds;

    private void TellWhoIsInView()
    {
        if (_inViewHolds > 0)
        {
            return;
        }

        bool uncovered = this.IsAppInFront
            && !this.IsWorkspaceLocked
            && !this.IsShowingChooseServer
            && !this.Settings.IsOpen
            && !this.PrivacyNotice.IsBlocking
            && !this.RequiredPassword.IsBlocking;
        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.Navigation.IsInView = uncovered && ReferenceEquals(workspace, this.ActiveWorkspace);
        }
    }

    // Several of the inputs change in one step; only the outcome counts.
    private InViewHold HoldInView()
    {
        _inViewHolds++;
        return new InViewHold(this);
    }

    partial void OnIsWorkspaceLockedChanged(bool value)
    {
        // What a notification still shows is as private as what the lock covers.
        if (value)
        {
            _alerts?.Clear();
        }

        _pictures.SetLocked(value);

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.SetCustomerBookLocked(value);
        }

        this.TellWhoIsInView();
        this.GoOnRestoring();
    }

    partial void OnIsShowingChooseServerChanged(bool value)
    {
        // Something else took the screen: a workspace or closed data. What comes after it is not the start any more.
        if (!value)
        {
            this.EndStartScreen();
        }

        this.TellWhoIsInView();
        this.GoOnRestoring();
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.IsOpen))
        {
            this.OnPropertyChanged(nameof(this.IsUpdateBannerVisible));
            this.TellWhoIsInView();
        }
    }

    private void OnRequiredPasswordChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RequiredPasswordViewModel.IsBlocking))
        {
            this.TellWhoIsInView();
            if (this.RequiredPassword.IsBlocking)
            {
                this.EndStartScreen();
            }

            this.GoOnRestoring();
        }
    }

    private readonly struct InViewHold(AppShellViewModel shell) : IDisposable
    {
        public void Dispose()
        {
            shell._inViewHolds--;
            shell.TellWhoIsInView();
        }
    }
}
