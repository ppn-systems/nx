// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>The quiet line above the first message of a conversation that was paged back to its start.</summary>
public sealed class HistoryStartEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="HistoryStartEntryViewModel"/>.</summary>
    public HistoryStartEntryViewModel(string label) => this.Label = label;

    /// <summary>Localized line.</summary>
    public string Label { get; }
}

/// <summary>Where messages are missing between two held parts of a conversation.</summary>
public sealed partial class HistoryGapEntryViewModel : TimelineEntryViewModel
{
    internal HistoryGapEntryViewModel(int gapId, string missingText, string actionText, string loadingText, string failedText, bool canLoad, Action<HistoryGapEntryViewModel>? load)
    {
        this.GapId = gapId;
        this.MissingText = missingText;
        this.ActionText = actionText;
        this.LoadingText = loadingText;
        this.FailedText = failedText;
        this.CanLoad = canLoad;
        this.LoadCommand = new RelayCommand(() => load?.Invoke(this));
    }

    internal int GapId { get; }

    /// <summary>The last message before the gap.</summary>
    public Guid MessageAbove { get; internal set; }

    /// <summary>The first message after the gap.</summary>
    public Guid MessageBelow { get; internal set; }

    /// <summary>Localized name of the row while it only offers to load.</summary>
    public string MissingText { get; }

    /// <summary>What a screen reader calls the row: how the load stands.</summary>
    public string AccessibleName => this.HasFailed ? this.FailedText : this.IsLoading ? this.LoadingText : this.MissingText;

    /// <summary>Localized button label.</summary>
    public string ActionText { get; }

    /// <summary>Localized progress line.</summary>
    public string LoadingText { get; }

    /// <summary>Localized failure line.</summary>
    public string FailedText { get; }

    /// <summary>Whether the reader may load what is missing; elsewhere than an internal room of one's own, it is only shown.</summary>
    public bool CanLoad { get; }

    /// <summary>Loads the next page of what is missing.</summary>
    public ICommand LoadCommand { get; }

    /// <summary>A page is on its way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsLoading { get; set; }

    /// <summary>The last attempt failed; only a press tries again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool HasFailed { get; set; }

    /// <summary>After a failure the button waits, as the older-history strip does.</summary>
    [ObservableProperty]
    public partial bool IsCooling { get; set; }

    /// <summary>Whether the button is shown.</summary>
    public bool ShowAction => this.CanLoad && !this.IsLoading;

    partial void OnIsLoadingChanged(bool value) => this.OnPropertyChanged(nameof(this.ShowAction));
}
