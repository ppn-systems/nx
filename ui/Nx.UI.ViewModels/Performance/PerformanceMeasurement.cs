// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Performance;

/// <summary>
/// One running measurement over one workspace: the gaps between the frames a view tells it about, the lists that moved,
/// and the rooms that were opened. It exists only while something is measured; <see cref="Dispose"/> lets go of the
/// workspace.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class PerformanceMeasurement : IDisposable
{
    private static readonly TimeSpan s_longestGap = TimeSpan.FromSeconds(30);

    private readonly PerformanceRecorder _recorder;
    private readonly TimeProvider _time;
    private readonly Func<bool> _isHidden;
    private readonly WorkspaceViewModel _workspace;
    private bool _disposed;

    private bool _hasFrame;
    private bool _wasHidden;
    private long _lastFrame;
    private int _moved;

    // The room that is being opened, or Guid.Empty.
    private Guid _opening;
    private long _openedAt;
    private bool _rowsBuilt;
    private bool _waited;
    private bool _laidOutNextFrame;

    internal PerformanceMeasurement(PerformanceRecorder recorder, TimeProvider time, WorkspaceViewModel workspace, Func<bool> isHidden)
    {
        _recorder = recorder;
        _time = time;
        _workspace = workspace;
        _isHidden = isHidden;
        workspace.Room.PropertyChanged += this.OnRoomChanged;
        workspace.Room.MessagesLoading.PropertyChanged += this.OnPlaceholderChanged;
        workspace.Navigation.PropertyChanged += this.OnNavigationChanged;
        workspace.MessageTimeline.RowsBuilt += this.OnRowsBuilt;
    }

    /// <summary>
    /// How often a frame, a scroll or a change of the workspace came in, also after the end: that it stays is how a test
    /// sees that nothing is left listening.
    /// </summary>
    public long Reached { get; private set; }

    /// <summary>A list moved vertically since the frame before.</summary>
    public void Moved(PerformanceList list)
    {
        this.Reached++;
        _moved |= 1 << (int)list;
    }

    /// <summary>
    /// A frame began, before its layout. Allocates nothing. While the settings are open nothing is counted, also not the
    /// gap that ends with the first frame after them.
    /// </summary>
    public void Frame()
    {
        this.Reached++;
        if (_disposed)
        {
            return;
        }

        long now = _time.GetTimestamp();
        bool hidden = _isHidden();
        TimeSpan gap = _time.GetElapsedTime(_lastFrame, now);

        // A gap this long is a computer that slept, not a frame: it counts nowhere, nor does a room that opened across it.
        bool slept = _hasFrame && gap > s_longestGap;
        if (slept)
        {
            _opening = Guid.Empty;
            _laidOutNextFrame = false;
        }

        if (_hasFrame && !hidden && !_wasHidden && !slept)
        {
            // While a room opens its frames are the room's: no list counts them.
            _recorder.Frame(gap, _opening == Guid.Empty ? _moved : 0);
        }

        _hasFrame = true;
        _wasHidden = hidden;
        _lastFrame = now;
        _moved = 0;
        this.FollowOpening(now);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _workspace.Room.PropertyChanged -= this.OnRoomChanged;
        _workspace.Room.MessagesLoading.PropertyChanged -= this.OnPlaceholderChanged;
        _workspace.Navigation.PropertyChanged -= this.OnNavigationChanged;
        _workspace.MessageTimeline.RowsBuilt -= this.OnRowsBuilt;
    }

    // The callback runs before the layout of its frame: rows seen here are laid out when the next one runs.
    private void FollowOpening(long now)
    {
        if (_opening == Guid.Empty)
        {
            return;
        }

        if (!this.IsOnScreen(_opening))
        {
            // Left before it stood, or opened for its panels alone.
            _opening = Guid.Empty;
        }
        else if (_laidOutNextFrame)
        {
            _recorder.Opened(_time.GetElapsedTime(_openedAt, now), _waited);
            _opening = Guid.Empty;
        }
        else if (_rowsBuilt && !_workspace.Room.MessagesLoading.IsShown)
        {
            if (this.HasMessageRow())
            {
                _laidOutNextFrame = true;
            }
            else
            {
                // A room without messages, or one that was not answered.
                _opening = Guid.Empty;
            }
        }
    }

    private bool IsOnScreen(Guid roomId)
    {
        WorkspaceNavigationViewModel navigation = _workspace.Navigation;
        return _workspace.Room.ActiveRoomId == roomId
            && navigation.ActiveSection is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel
            && (!navigation.IsCompactLayout || (navigation.IsMobileConversationOpen && !navigation.IsMobileDetailsOpen));
    }

    private bool HasMessageRow()
    {
        // By index: an enumerator would be an allocation of each frame.
        ObservableRangeList<TimelineEntryViewModel> entries = _workspace.MessageTimeline.TimelineEntries;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] is ITimelineMessageRow)
            {
                return true;
            }
        }

        return false;
    }

    private void Begin(Guid roomId, bool rowsBuilt)
    {
        _opening = roomId;
        _openedAt = _time.GetTimestamp();
        _rowsBuilt = rowsBuilt;
        _waited = _workspace.Room.MessagesLoading.IsShown;
        _laidOutNextFrame = false;
    }

    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        this.Reached++;
        if (e.PropertyName != nameof(ActiveRoomViewModel.ActiveRoomId))
        {
            return;
        }

        if (_workspace.Room.ActiveRoomId == Guid.Empty)
        {
            _opening = Guid.Empty;
        }
        else
        {
            this.Begin(_workspace.Room.ActiveRoomId, rowsBuilt: false);
        }
    }

    // On a phone the room left last opens again with no other change than this one; its rows stand already.
    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        this.Reached++;
        Guid roomId = _workspace.Room.ActiveRoomId;
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen)
            && _workspace.Navigation is { IsCompactLayout: true, IsMobileConversationOpen: true }
            && roomId != Guid.Empty
            && roomId != _opening)
        {
            this.Begin(roomId, rowsBuilt: true);
        }
    }

    private void OnRowsBuilt()
    {
        this.Reached++;
        _rowsBuilt = true;
    }

    private void OnPlaceholderChanged(object? sender, PropertyChangedEventArgs e)
    {
        this.Reached++;
        if (e.PropertyName != nameof(LoadingPlaceholder.IsShown))
        {
            return;
        }

        if (_workspace.Room.MessagesLoading.IsShown)
        {
            _waited = true;
        }
        else if (!this.HasMessageRow())
        {
            // Taken away with nothing to show: the load brought nothing or failed.
            _opening = Guid.Empty;
        }
    }
}
