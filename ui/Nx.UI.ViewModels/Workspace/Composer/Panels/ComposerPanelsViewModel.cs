// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Composer.Panels;

/// <summary>The panels below the composer in the compact layout: tool grid, sticker drawer and quick-reply drawer, one at a time.</summary>
public sealed partial class ComposerPanelsViewModel : ObservableObject
{
    private readonly Func<bool> _isCompactLayout;

    /// <summary>Initializes a new <see cref="ComposerPanelsViewModel"/>.</summary>
    public ComposerPanelsViewModel(Func<bool> isCompactLayout)
    {
        ArgumentNullException.ThrowIfNull(isCompactLayout);
        _isCompactLayout = isCompactLayout;
    }

    /// <summary>True when the expandable mobile 4x2 composer tool grid is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileToolsPanelVisible))]
    public partial bool IsMobileToolsOpen { get; set; }

    /// <summary>True when the mobile inline quick-replies drawer below the composer is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileQuickRepliesPanelVisible))]
    public partial bool IsMobileQuickRepliesOpen { get; set; }

    /// <summary>True when the mobile inline sticker/emoji drawer below the composer is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileStickerPanelVisible))]
    public partial bool IsMobileStickerOpen { get; set; }

    /// <summary>True when the mobile 4x2 colorful tool grid below the composer should be visible.</summary>
    public bool IsMobileToolsPanelVisible => _isCompactLayout() && this.IsMobileToolsOpen;

    /// <summary>True when the mobile inline quick-replies drawer should be visible.</summary>
    public bool IsMobileQuickRepliesPanelVisible => _isCompactLayout() && this.IsMobileQuickRepliesOpen;

    /// <summary>True when the mobile inline sticker/emoji drawer should be visible.</summary>
    public bool IsMobileStickerPanelVisible => _isCompactLayout() && this.IsMobileStickerOpen;

    /// <summary>Closes the mobile tool grid, quick-reply drawer and sticker drawer.</summary>
    public void CloseAll()
    {
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
    }

    /// <summary>Re-reads the layout after it changed.</summary>
    public void NotifyLayoutChanged()
    {
        this.OnPropertyChanged(nameof(this.IsMobileToolsPanelVisible));
        this.OnPropertyChanged(nameof(this.IsMobileQuickRepliesPanelVisible));
        this.OnPropertyChanged(nameof(this.IsMobileStickerPanelVisible));
    }

    /// <summary>Toggles the expandable 4x2 mobile composer tool grid.</summary>
    [RelayCommand]
    private void ToggleMobileTools()
    {
        bool next = !this.IsMobileToolsOpen;
        this.IsMobileToolsOpen = next;
        if (next)
        {
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
        }
    }

    /// <summary>Toggles the inline mobile sticker/emoji drawer below the composer.</summary>
    [RelayCommand]
    private void ToggleMobileSticker()
    {
        bool next = !this.IsMobileStickerOpen;
        this.IsMobileStickerOpen = next;
        if (next)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
        }
    }

    /// <summary>Toggles the inline mobile quick-replies drawer below the composer.</summary>
    [RelayCommand]
    private void ToggleMobileQuickReplies()
    {
        bool next = !this.IsMobileQuickRepliesOpen;
        this.IsMobileQuickRepliesOpen = next;
        if (next)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileStickerOpen = false;
        }
    }
}
