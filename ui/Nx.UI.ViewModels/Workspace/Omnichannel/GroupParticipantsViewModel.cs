// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// Read-only list of the people who have written in the active group conversation. Names live in memory only:
/// they are dropped on conversation switch and when the details close, and are never logged or stored.
/// </summary>
public sealed partial class GroupParticipantsViewModel : ObservableObject, IDisposable
{
    // The shortest time from the start of one quiet read to the start of the next.
    private static readonly TimeSpan s_rereadGap = TimeSpan.FromSeconds(10);

    private readonly IGroupParticipantClient? _client;
    private readonly TimeProvider _time;
    private readonly HashSet<Guid> _senders = [];
    private readonly LocalizationService _loc;
    private readonly Func<bool> _isDetailsOpen;
    private Guid _conversationId;
    private bool _isGroup;
    private bool _loaded;
    private int _shown;
    private int _total;
    private bool _truncated;
    private bool _hasCounts;
    private CancellationTokenSource? _cts;

    // Non-null while quiet reads are due or running for the shown conversation.
    private CancellationTokenSource? _rereads;
    private bool _stale;
    private long? _rereadAt;

    /// <summary>Creates the panel; a <see langword="null"/> <paramref name="client"/> keeps it hidden.</summary>
    public GroupParticipantsViewModel(IGroupParticipantClient? client, LocalizationService localization, Func<bool> isDetailsOpen, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(isDetailsOpen);
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _client = client;
        _loc = localization;
        _isDetailsOpen = isDetailsOpen;
    }

    /// <summary>Participants of the active group conversation.</summary>
    public ObservableRangeList<GroupParticipantItemViewModel> Items { get; } = [];

    /// <summary>True while a load is running.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True when the last load failed.</summary>
    [ObservableProperty]
    public partial bool HasError { get; set; }

    /// <summary>True when the last load succeeded with no participant.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>True when at least one participant is shown.</summary>
    [ObservableProperty]
    public partial bool HasItems { get; set; }

    /// <summary>Localized "N of M members" text.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>Localized hint shown when the list is partial.</summary>
    [ObservableProperty]
    public partial string PartialHint { get; set; } = string.Empty;

    /// <summary>True when the list does not cover every member of the group.</summary>
    [ObservableProperty]
    public partial bool IsPartial { get; set; }

    /// <summary>True when the section applies: a client exists and the active conversation is a group.</summary>
    public bool IsVisible => _client is not null && _conversationId != Guid.Empty && _isGroup;

    /// <summary>Localized section header.</summary>
    public string HeaderText => _loc.GroupParticipantsHeader;

    /// <summary>Localized loading text.</summary>
    public string LoadingText => _loc.GroupParticipantsLoading;

    /// <summary>Localized empty-state text.</summary>
    public string EmptyText => _loc.GroupParticipantsEmpty;

    /// <summary>Localized error text.</summary>
    public string ErrorText => _loc.GroupParticipantsError;

    /// <summary>Localized retry label.</summary>
    public string RetryText => _loc.GroupParticipantsRetry;

    /// <summary>Selects the conversation to show; cancels the running load and drops the previous names.</summary>
    public void SetConversation(Guid conversationId, bool isOmnichannelGroup)
    {
        if (conversationId == _conversationId && isOmnichannelGroup == _isGroup)
        {
            return;
        }

        this.CancelAndClear();
        _conversationId = conversationId;
        _isGroup = isOmnichannelGroup;
        this.OnPropertyChanged(nameof(this.IsVisible));
        this.RefreshIfNeeded();
    }

    /// <summary>Called when the details pane opens or closes: loads on open, drops the names on close.</summary>
    public void NotifyDetailsOpenChanged()
    {
        if (!_isDetailsOpen())
        {
            this.CancelAndClear();
            return;
        }

        this.RefreshIfNeeded();
    }

    /// <summary>Loads the participants of the active conversation when the section is visible and the details are open.</summary>
    public async Task RefreshAsync()
    {
        if (_client is null || !this.IsVisible || !_isDetailsOpen() || _cts is not null || _loaded)
        {
            return;
        }

        // This read is newer than whatever a quiet one was due for.
        this.StopRereads();
        Guid conversationId = _conversationId;
        CancellationTokenSource cts = new();
        _cts = cts;
        this.HasError = false;
        this.IsEmpty = false;
        this.IsLoading = true;
        try
        {
            GroupParticipantList list = await _client.GetAsync(conversationId, cts.Token).ConfigureAwait(true);
            if (!ReferenceEquals(_cts, cts) || cts.IsCancellationRequested || conversationId != _conversationId)
            {
                return;
            }

            this.Apply(list);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by a conversation switch or details close; nothing to show.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (ReferenceEquals(_cts, cts) && !cts.IsCancellationRequested)
            {
                this.Items.Clear();
                this.HasItems = false;
                this.HasError = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                this.IsLoading = false;
                this.StartRereads();
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// A customer wrote in <paramref name="conversationId"/>: a sender who is not listed makes the open section read again.
    /// </summary>
    public void NoteSender(Guid conversationId, Guid senderId)
    {
        if (conversationId == _conversationId && !_senders.Contains(senderId))
        {
            this.ReadAgain();
        }
    }

    /// <summary>
    /// Reads the shown list again without a loading state: at most once in 10 seconds, with one trailing read for what
    /// came in between. The rows stay until the answer replaces them, and a failed read keeps them.
    /// </summary>
    public void ReadAgain()
    {
        if (_client is null || !this.IsVisible || !_isDetailsOpen())
        {
            return;
        }

        _stale = true;
        this.StartRereads();
    }

    /// <summary>Raises the localized text properties and recomputes the count and hint after a language change.</summary>
    public void RefreshLocalizedText()
    {
        this.OnPropertyChanged(nameof(this.HeaderText));
        this.OnPropertyChanged(nameof(this.LoadingText));
        this.OnPropertyChanged(nameof(this.EmptyText));
        this.OnPropertyChanged(nameof(this.ErrorText));
        this.OnPropertyChanged(nameof(this.RetryText));
        this.ApplyCountTexts();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        this.CancelAndClear();
        _rereads?.Dispose();
    }

    [RelayCommand]
    private Task RetryAsync() => this.RefreshAsync();

    private void RefreshIfNeeded() => _ = this.RefreshAsync();

    // While the first read is out, it starts them when it ends.
    private void StartRereads()
    {
        if (_stale && _rereads is null && _cts is null)
        {
            CancellationTokenSource rereads = new();
            _rereads = rereads;
            _ = this.RereadAsync(rereads);
        }
    }

    private void StopRereads()
    {
        _rereads?.Cancel();
        _rereads?.Dispose();
        _rereads = null;
        _stale = false;
    }

    private async Task RereadAsync(CancellationTokenSource rereads)
    {
        CancellationToken ct = rereads.Token;
        try
        {
            while (_stale && !ct.IsCancellationRequested)
            {
                TimeSpan rest = _rereadAt is { } last ? s_rereadGap - _time.GetElapsedTime(last) : TimeSpan.Zero;
                if (rest > TimeSpan.Zero)
                {
                    await Task.Delay(rest, _time, ct).ConfigureAwait(true);
                }

                _stale = false;
                _rereadAt = _time.GetTimestamp();
                await this.ReadQuietlyAsync(ct).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // The conversation or the details closed, or a full read took over.
        }
        finally
        {
            if (ReferenceEquals(_rereads, rereads))
            {
                _rereads = null;
                rereads.Dispose();
            }
        }
    }

    private async Task ReadQuietlyAsync(CancellationToken ct)
    {
        try
        {
            GroupParticipantList list = await _client!.GetAsync(_conversationId, ct).ConfigureAwait(true);
            if (!ct.IsCancellationRequested && list.Status == OpStatus.Ok)
            {
                this.Apply(list);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // What is shown stays; the next new sender or reconnect reads again.
        }
    }

    private void Apply(GroupParticipantList list)
    {
        if (list.Status != OpStatus.Ok)
        {
            this.Items.Clear();
            this.HasItems = false;
            this.HasError = true;
            return;
        }

        List<GroupParticipantItemViewModel> rows = new(list.Items.Count);
        foreach (GroupParticipantItem item in list.Items)
        {
            rows.Add(new GroupParticipantItemViewModel(item));
        }

        this.Items.ReplaceAll(rows);
        _senders.Clear();
        foreach (GroupParticipantItem item in list.Items)
        {
            _ = _senders.Add(GroupSenderIdentity.ToSenderId(item.ProviderUserId));
        }

        _loaded = true;
        this.HasError = false;
        this.HasItems = rows.Count > 0;
        this.IsEmpty = rows.Count == 0;
        _shown = rows.Count;
        _total = Math.Max(list.GroupMemberCount, 0);
        _truncated = list.Truncated;
        _hasCounts = true;
        this.ApplyCountTexts();
    }

    private void ApplyCountTexts()
    {
        if (!_hasCounts)
        {
            this.CountText = string.Empty;
            this.PartialHint = string.Empty;
            this.IsPartial = false;
            return;
        }

        int total = _total > 0 ? Math.Max(_total, _shown) : 0;
        this.CountText = total > 0
            ? _loc.Format("GroupParticipantsCountFormat", _shown, total)
            : _loc.Format("GroupParticipantsShownOnlyFormat", _shown);
        this.IsPartial = _truncated || (total > 0 && _shown < total);
        this.PartialHint = this.IsPartial ? _loc.GroupParticipantsPartialHint : string.Empty;
    }

    private void CancelAndClear()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;
        cts?.Cancel();
        this.StopRereads();
        _rereadAt = null;
        _senders.Clear();

        this.Items.Clear();
        _loaded = false;
        _hasCounts = false;
        _shown = 0;
        _total = 0;
        _truncated = false;
        this.IsLoading = false;
        this.HasError = false;
        this.IsEmpty = false;
        this.HasItems = false;
        this.IsPartial = false;
        this.CountText = string.Empty;
        this.PartialHint = string.Empty;
    }
}
