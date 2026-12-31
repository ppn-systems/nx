// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Nx.UI.ViewModels.Onboarding;

namespace Nx.UI.Components.Views.Onboarding;

/// <summary>
/// Choose-server view: server address entry, TOFU public-key confirmation, then sign-in.
/// </summary>
public sealed partial class ChooseServerView : UserControl
{
    private ChooseServerViewModel? _viewModel;

    /// <summary>Initializes a new <see cref="ChooseServerView"/>.</summary>
    public ChooseServerView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
    }

    // Enter is the return key of a phone's keyboard: it goes on to the next field, and after the last one it acts.
    private void OnServerAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (IsPlainEnter(e) && _viewModel is { IsBusy: false } viewModel)
        {
            e.Handled = true;
            viewModel.ProbeServerCommand.Execute(null);
        }
    }

    private void OnSlugKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.EmailBox);

    private void OnEmailKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.PasswordBox);

    private void OnPasswordKeyDown(object? sender, KeyEventArgs e)
    {
        if (IsPlainEnter(e) && _viewModel is { CanSignInWithPassword: true } viewModel)
        {
            e.Handled = true;
            viewModel.SignInPasswordCommand.Execute(null);
        }
    }

    private static bool IsPlainEnter(KeyEventArgs e) => e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None;

    private static void MoveOn(KeyEventArgs e, TextBox next)
    {
        if (IsPlainEnter(e))
        {
            e.Handled = true;
            _ = next.Focus();
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _viewModel?.PropertyChanged -= this.OnViewModelChanged;
        _viewModel = this.DataContext as ChooseServerViewModel;
        _viewModel?.PropertyChanged += this.OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A password shown once must not leave the next one typed here in the open.
        if (e.PropertyName == nameof(ChooseServerViewModel.PasswordInput) && string.IsNullOrEmpty(_viewModel?.PasswordInput))
        {
            this.PasswordBox.RevealPassword = false;
        }

        if (e.PropertyName is nameof(ChooseServerViewModel.HasError) or nameof(ChooseServerViewModel.ErrorMessage)
            && _viewModel is { HasError: true })
        {
            // The keyboard may cover it, and it is laid out only after this.
            Dispatcher.UIThread.Post(this.ShowError, DispatcherPriority.Background);
        }
    }

    private void ShowError()
        => new Control[] { this.SignInError, this.ConnectError }
            .FirstOrDefault(static banner => banner.IsEffectivelyVisible)?
            .BringIntoView();
}
