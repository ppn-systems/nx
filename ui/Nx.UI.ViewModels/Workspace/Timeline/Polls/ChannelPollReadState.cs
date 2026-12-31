// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>What the last press of a results button came to.</summary>
public enum ChannelPollReadNotice
{
    /// <summary>Nothing to say.</summary>
    None,

    /// <summary>The results could not be loaded.</summary>
    Failed,

    /// <summary>They were loaded a moment ago.</summary>
    TooSoon,
}

/// <summary>What the member did with one platform poll, kept while its row is built again.</summary>
public sealed class ChannelPollReadState
{
    /// <summary>Raised when any of it changed.</summary>
    public event Action? Changed;

    /// <summary>Whether a read is on its way.</summary>
    public bool IsReading { get; private set; }

    /// <summary>What the last press came to.</summary>
    public ChannelPollReadNotice Notice { get; private set; }

    /// <summary>Whether every option is shown.</summary>
    public bool ShowsAll { get; private set; }

    // The version of the poll when the notice was said; a newer poll answers it.
    internal int NoticeVersion { get; private set; }

    internal void Start()
    {
        this.IsReading = true;
        this.Notice = ChannelPollReadNotice.None;
        this.Changed?.Invoke();
    }

    internal void Finish(ChannelPollReadNotice notice, int version)
    {
        this.IsReading = false;
        this.Notice = notice;
        this.NoticeVersion = version;
        this.Changed?.Invoke();
    }

    internal void ShowAll()
    {
        this.ShowsAll = true;
        this.Changed?.Invoke();
    }
}
