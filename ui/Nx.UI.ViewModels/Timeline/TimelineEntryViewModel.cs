// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Base ViewModel for typed items rendered inside the virtualized conversation timeline.
/// </summary>
public abstract partial class TimelineEntryViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="TimelineEntryViewModel"/>.</summary>
    protected TimelineEntryViewModel(string entryKey) => this.EntryKey = entryKey;

    /// <summary>Stable key identifying this timeline row.</summary>
    public string EntryKey { get; }
}
