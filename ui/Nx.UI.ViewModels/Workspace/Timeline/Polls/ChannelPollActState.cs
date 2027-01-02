// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>What the member marked and asked for on one platform poll, kept on this device while its row is built again.</summary>
public sealed class ChannelPollActState
{
    private HashSet<int>? _marked;

    // The version of the poll the marks were made on.
    private int _markedVersion;

    /// <summary>Raised when any of it changed.</summary>
    public event Action? Changed;

    /// <summary>Whether a vote or an end is on its way.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>How the last request came out, when there is something to say.</summary>
    public ChannelPollActResult? Result { get; private set; }

    // The version of the poll when that was said; a newer poll answers it.
    internal int ResultVersion { get; private set; }

    internal IReadOnlySet<int>? Marked => _marked;

    /// <summary>A poll that changed drops the unsent marks and says so.</summary>
    internal void Follow(int version)
    {
        if (_marked is null || _markedVersion == version || this.IsBusy)
        {
            return;
        }

        _marked = null;
        this.Result = ChannelPollActResult.Changed;
        this.ResultVersion = version;
    }

    internal void Toggle(int position, IEnumerable<int> chosen, bool multiple, int version)
    {
        if (this.IsBusy)
        {
            return;
        }

        _marked ??= [.. chosen];
        _markedVersion = version;
        this.Result = null;
        if (!_marked.Remove(position))
        {
            if (!multiple)
            {
                _marked.Clear();
            }

            _ = _marked.Add(position);
        }

        this.Changed?.Invoke();
    }

    /// <summary>The marked positions in order; the whole choice that one send carries.</summary>
    internal IReadOnlyList<int> Choice => _marked is null ? [] : [.. _marked.Order()];

    internal void Start()
    {
        this.IsBusy = true;
        this.Result = null;
        this.Changed?.Invoke();
    }

    internal void Finish(ChannelPollActResult result, int version)
    {
        this.IsBusy = false;
        _marked = null;
        this.Result = result == ChannelPollActResult.Done ? null : result;
        this.ResultVersion = version;
        this.Changed?.Invoke();
    }
}

/// <summary>The words of an outcome.</summary>
internal static class ChannelPollActText
{
    public static string Of(LocalizationService loc, ChannelPollActResult result, string platform)
        => result switch
        {
            ChannelPollActResult.Changed => loc.ChannelPollChangedNotice,
            ChannelPollActResult.Busy => loc.ChannelPollBusy,
            ChannelPollActResult.Limited => loc.ChannelPollLimit,
            ChannelPollActResult.Refused => loc.Format(nameof(LocalizationService.ChannelPollRefused), platform),
            ChannelPollActResult.Unknown => loc.Format(nameof(LocalizationService.ChannelPollUnknown), platform),
            ChannelPollActResult.NotSent => loc.Format(nameof(LocalizationService.ChannelPollNotSent), platform),
            ChannelPollActResult.Done => string.Empty,
            _ => string.Empty,
        };
}
