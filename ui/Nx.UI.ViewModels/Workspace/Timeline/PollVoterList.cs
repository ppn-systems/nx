// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// The names shown under one option of one poll. It outlives the message row, which is built again at every change: an
/// opened list stays open and is read again when the poll changed.
/// </summary>
public sealed partial class PollVoterList : ObservableObject
{
    private Func<Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>>? _read;
    private IReadOnlyList<PollVoterItem> _voters = [];

    // How many names are asked for; none until the list is opened.
    private int _wanted;
    private long _version;
    private bool _stale;
    private bool _reading;
    private bool _paused;

    /// <summary>The names loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoters))]
    public partial string VotersText { get; set; } = string.Empty;

    /// <summary>The members loaded.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PollVoterItem> Items { get; set; } = [];

    /// <summary>Whether names are on their way.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Whether the last read failed.</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    /// <summary>Whether a read ended with the names shown, none included.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Whether more names follow.</summary>
    [ObservableProperty]
    public partial bool HasMoreVoters { get; set; }

    /// <summary>Whether names are shown.</summary>
    public bool HasVoters => this.VotersText.Length > 0;

    // A row built from a state of the poll. read is null while the names may not be asked for: what is shown stays.
    internal void Follow(long version, Func<Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>>? read)
    {
        _read = read;
        if (read is null || version == _version)
        {
            return;
        }

        _version = version;
        if (_paused)
        {
            _stale = true;
        }
        else if (_wanted > 0)
        {
            _ = this.ReadAsync();
        }
    }

    // Shown again: read only when the poll changed or the last read failed, so that opening costs one read.
    internal Task OpenAsync()
    {
        _paused = false;
        if (_wanted == 0)
        {
            return this.ShowAsync();
        }

        return _stale || this.HasFailed ? this.ReadAsync() : Task.CompletedTask;
    }

    // Nobody looks at the names: a change of the poll is read when they are shown again.
    internal void Pause() => _paused = true;

    internal Task RetryAsync() => this.ReadAsync();

    internal Task ShowAsync()
    {
        _paused = false;
        _wanted = 1;
        return this.ReadAsync();
    }

    internal Task ShowMoreAsync()
    {
        _wanted = _voters.Count + 1;
        return this.ReadAsync();
    }

    // One read at a time, and only the answer to the latest ask is shown. A failed read leaves the last names.
    private async Task ReadAsync()
    {
        _stale = true;
        if (_reading)
        {
            return;
        }

        _reading = true;
        this.IsLoading = true;
        this.HasFailed = false;
        try
        {
            while (_stale && _read is { } read)
            {
                _stale = false;
                List<PollVoterItem> names = [];
                bool hasMore = true;
                bool failed = false;
                while (hasMore && names.Count < _wanted)
                {
                    if (await read(names.Count == 0 ? Guid.Empty : names[^1].MemberId).ConfigureAwait(true) is not { } page)
                    {
                        failed = true;
                        break;
                    }

                    names.AddRange(page.Voters);
                    hasMore = page.HasMore && page.Voters.Count > 0;
                }

                this.HasFailed = failed && !_stale;
                if (!failed && !_stale)
                {
                    this.IsLoaded = true;
                    this.Items = names;
                    _voters = names;
                    this.VotersText = string.Join(", ", names.Select(static v => v.DisplayName));
                    this.HasMoreVoters = hasMore;
                }
            }

            // Nobody can be asked now, offline or overseeing.
            if (_read is null && !this.IsLoaded)
            {
                this.HasFailed = true;
            }
        }
        finally
        {
            _reading = false;
            this.IsLoading = false;
        }
    }
}
