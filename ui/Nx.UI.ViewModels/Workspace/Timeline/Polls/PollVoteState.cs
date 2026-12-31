// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>
/// What the member asked of one poll and the server has not shown yet. It outlives the message row, which is built
/// again at every change. One request is on its way at a time; a tap meanwhile changes what is asked next.
/// </summary>
public sealed class PollVoteState
{
    // The version of the poll on screen at the last tap: a later one is the server's word.
    private long _tappedVersion;

    /// <summary>The choice asked for; <see langword="null"/> when the server's choice is the one shown.</summary>
    public int? WantedMask { get; private set; }

    /// <summary>Whether a request is on its way.</summary>
    public bool IsSending { get; private set; }

    /// <summary>The option that holds the keyboard focus, kept for the row that replaces the one on screen.</summary>
    public int? FocusedOption { get; set; }

    /// <summary>Raised when what is asked for changed.</summary>
    public event Action? Changed;

    // A row built from a state of the poll: the wish is met, or the server said something else since.
    internal void Follow(long version, int viewerMask)
    {
        if (!this.IsSending && this.WantedMask is { } wanted && (wanted == viewerMask || version > _tappedVersion))
        {
            this.WantedMask = null;
        }
    }

    internal async Task ToggleAsync(int bit, bool multiple, int viewerMask, long version, Func<int, Task<bool>> send)
    {
        int current = this.WantedMask ?? viewerMask;
        this.WantedMask = multiple ? current ^ bit : (current & bit) != 0 ? 0 : bit;
        _tappedVersion = version;
        this.Changed?.Invoke();
        if (this.IsSending)
        {
            return;
        }

        this.IsSending = true;
        try
        {
            int sent = this.WantedMask.Value;
            do
            {
                sent = this.WantedMask ?? sent;
                if (!await send(sent).ConfigureAwait(true))
                {
                    // Refused or unanswered: the server's choice is shown again.
                    this.WantedMask = null;
                    return;
                }
            }
            while (this.WantedMask != sent);
        }
        finally
        {
            this.IsSending = false;
            this.Changed?.Invoke();
        }
    }
}
