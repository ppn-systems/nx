// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;

namespace Nx.UI.Components.Views.Composer;

/// <summary>What sits above the composer: typing, quote-reply, suggestions, the channel mention popup and the clipboard link.</summary>
public sealed partial class ComposerContextView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private ChannelMentionPickerViewModel? _attachedPicker;

    /// <summary>Initializes a new <see cref="ComposerContextView"/>.</summary>
    public ComposerContextView()
    {
        this.InitializeComponent();
        ChannelMentionList.AddHandler(TappedEvent, this.OnChannelMentionTapped);
        this.DataContextChanged += this.OnDataContextChanged;
    }

    /// <summary>Raised when a row of the channel mention popup is tapped; the composer input accepts it.</summary>
    public event EventHandler<ChannelMentionTappedEventArgs>? ChannelMentionTapped;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedPicker is not null)
        {
            _attachedPicker.PropertyChanged -= this.OnPickerPropertyChanged;
            _attachedPicker.Candidates.CollectionChanged -= this.OnPickerCandidatesChanged;
            _attachedPicker = null;
        }

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedPicker = _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker;
            _attachedPicker.PropertyChanged += this.OnPickerPropertyChanged;
            _attachedPicker.Candidates.CollectionChanged += this.OnPickerCandidatesChanged;
        }
    }

    private void OnPickerStateChanged()
    {
        if (_attachedPicker is null)
        {
            return;
        }

        int index = _attachedPicker.SelectedIndex;
        ChannelMentionList.SelectedIndex = index;
        if (index >= 0)
        {
            ChannelMentionList.ScrollIntoView(index);
        }
    }

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChannelMentionPickerViewModel.SelectedIndex))
        {
            this.OnPickerStateChanged();
        }
    }

    private void OnPickerCandidatesChanged(object? sender, NotifyCollectionChangedEventArgs e) => this.OnPickerStateChanged();

    private void OnChannelMentionTapped(object? sender, TappedEventArgs e)
    {
        if (_attachedVm is null || (e.Source as Control)?.DataContext is not ChannelMentionCandidateViewModel row)
        {
            return;
        }

        int index = _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        ChannelMentionTappedEventArgs tapped = new(index);
        this.ChannelMentionTapped?.Invoke(this, tapped);
        if (tapped.Accepted)
        {
            e.Handled = true;
        }
    }
}
