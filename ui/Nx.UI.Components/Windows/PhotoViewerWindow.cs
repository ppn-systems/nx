// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using Nx.UI.Components.Views.SharedMedia;
using Nx.UI.ViewModels.Workspace.SharedMedia;

namespace Nx.UI.Components.Windows;

/// <summary>
/// Standalone dark desktop window hosting <see cref="PhotoViewerView"/>.
/// </summary>
public sealed class PhotoViewerWindow : Window
{
    private readonly PhotoViewerViewModel _viewModel;
    private readonly PhotoViewerView _viewerView;
    private readonly Action<Window, bool>? _captureProtection;
    private bool _isClosingFromViewModel;

    /// <summary>
    /// Process-wide hook that excludes a native window from screenshots and recordings; installed by the desktop shell
    /// (the viewer is a separate OS window, so the main-window protection does not cover it).
    /// </summary>
    public static Action<Window, bool>? DefaultCaptureProtection { get; set; }

    /// <summary>Initializes a new <see cref="PhotoViewerWindow"/>.</summary>
    public PhotoViewerWindow(PhotoViewerViewModel viewModel, Action<Window, bool>? captureProtection = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        _captureProtection = captureProtection ?? DefaultCaptureProtection;

        this.Width = 1160;
        this.Height = 760;
        this.MinWidth = 760;
        this.MinHeight = 520;
        this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Background = new SolidColorBrush(Color.Parse("#0E1013"));
        this.Title = viewModel.WindowTitle;

        _viewerView = new PhotoViewerView
        {
            DataContext = viewModel,
        };
        this.Content = _viewerView;

        _viewModel.PropertyChanged += this.OnViewModelPropertyChanged;
    }

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        this.ApplyCaptureProtection();
        _ = _viewerView.Focus();
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        _viewModel.PropertyChanged -= this.OnViewModelPropertyChanged;
        if (!_isClosingFromViewModel && _viewModel.IsOpen)
        {
            _viewModel.IsOpen = false;
        }

        base.OnClosed(e);
    }

    private void ApplyCaptureProtection() => _captureProtection?.Invoke(this, _viewModel.IsSharingBlocked);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.IsSharingBlocked), StringComparison.Ordinal))
        {
            this.ApplyCaptureProtection();
            return;
        }

        if (string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.WindowTitle), StringComparison.Ordinal))
        {
            this.Title = _viewModel.WindowTitle;
        }
        else if (string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.IsOpen), StringComparison.Ordinal)
                 && !_viewModel.IsOpen)
        {
            _isClosingFromViewModel = true;
            this.Close();
        }
    }
}
