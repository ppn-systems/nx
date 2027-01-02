// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Ephemeral presence of the active room: who is typing, who has seen the caller's latest message, and the outgoing
/// typing throttle. Holds no persistent state; large rooms load aggregate counts once per room open and never on a push.
/// </summary>
public sealed partial class RoomPresenceViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan s_sendTrueInterval = TimeSpan.FromSeconds(3);

    private readonly IRoomPresenceSource _source;
    private readonly IActiveRoomContext _active;
    private readonly Func<IReadOnlyList<ConversationMemberItem>> _members;
    private readonly Func<bool> _typingEnabled;
    private readonly IUIDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly LocalizationService _loc;
    private readonly Action<ConversationRoomItem> _rebuildTimeline;
    private readonly TypingTracker _tracker;
    private readonly Dictionary<Guid, DateTimeOffset> _lastTrueSent = [];
    private CancellationTokenSource? _load;
    private ITimer? _expiryTimer;
    private Guid _loadedRoomId;
    private SeenByResult? _lastResult;
    private long? _latestOwnRoomSeq;
    private bool _disposed;

    /// <summary>Creates the presence view model and subscribes to <paramref name="source"/>.</summary>
    public RoomPresenceViewModel(
        IRoomPresenceSource source,
        IActiveRoomContext active,
        Func<IReadOnlyList<ConversationMemberItem>> members,
        Guid selfMemberId,
        Func<bool> typingEnabled,
        IUIDispatcher dispatcher,
        TimeProvider time,
        LocalizationService loc,
        Action<ConversationRoomItem> rebuildTimeline)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(typingEnabled);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(rebuildTimeline);

        _source = source;
        _active = active;
        _members = members;
        _typingEnabled = typingEnabled;
        _dispatcher = dispatcher;
        _time = time;
        _loc = loc;
        _rebuildTimeline = rebuildTimeline;
        _tracker = new TypingTracker(selfMemberId, time);

        _source.TypingChanged += this.OnTypingChanged;
        _source.ReadReceived += this.OnReadReceived;
        if (active is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += this.OnActiveContextChanged;
        }
    }

    /// <summary>Localized "A is typing…" text for the active room; empty when nobody is typing.</summary>
    [ObservableProperty]
    public partial string TypingLabel { get; private set; } = string.Empty;

    /// <summary>Read positions of the active room's other members, or <see langword="null"/> before they are loaded.</summary>
    [ObservableProperty]
    public partial RoomReadReceiptSummary? ReadSummary { get; private set; }

    /// <summary>
    /// Sends the caller's typing state for <paramref name="roomId"/>: <c>true</c> never when the preference is off and at most
    /// once per 3 s per room, <c>false</c> only once after a <c>true</c> was sent.
    /// </summary>
    public void SendTyping(Guid roomId, bool isTyping)
    {
        if (roomId == Guid.Empty || (isTyping && (!_typingEnabled() || !IsTypingAllowed(_active.ActiveRoom))))
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (isTyping)
        {
            if (_lastTrueSent.TryGetValue(roomId, out DateTimeOffset last) && now - last < s_sendTrueInterval)
            {
                return;
            }

            _lastTrueSent[roomId] = now;
        }
        else if (!_lastTrueSent.Remove(roomId))
        {
            return;
        }

        _ = this.SendSafeAsync(roomId, isTyping);
    }

    private static bool IsTypingAllowed(ConversationRoomItem? room)
        => room is null || (!room.IsOverseeReadOnly && RoomPostingRule.MayPost(room));

    /// <summary>Marks the caller's latest own message as seen when readers exist; other messages pass through unchanged.</summary>
    public IReadOnlyList<ChatMessageItem> ApplySeen(ConversationRoomItem room, IReadOnlyList<ChatMessageItem> messages)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(messages);
        RoomReadReceiptSummary? summary = this.ReadSummary;
        _lastResult = summary is null || room.RoomId != _loadedRoomId || IsPresenceExcluded(room)
            ? null
            : SeenByProjector.Project(messages, summary, this.NameOf);
        if (room.RoomId == _loadedRoomId)
        {
            _latestOwnRoomSeq = SeenByProjector.FindLatestOwn(messages)?.RoomSeq ?? long.MaxValue;
        }

        return SeenByProjector.ApplySeenState(messages, _lastResult);
    }

    /// <summary>"Seen by A, B +N" for the pill under <paramref name="messageId"/> in a group room; <see langword="null"/> otherwise.</summary>
    public string? SeenByLabel(Guid messageId)
    {
        ConversationRoomItem? room = _active.ActiveRoom;
        if (room is null || _lastResult is null || _lastResult.MessageId != messageId)
        {
            return null;
        }

        string label = SeenByProjector.FormatInlineLabel(_lastResult, room.Kind, _loc);
        return label.Length == 0 ? null : label;
    }

    /// <summary>"Seen by N" for a message of the caller in a large room, shown in the message-details dialog; empty otherwise.</summary>
    public string SeenByDetailText(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RoomReadReceiptSummary? summary = this.ReadSummary;
        if (summary is not { Enabled: true, IsAggregate: true } || !message.IsMine || message.RoomId != _loadedRoomId)
        {
            return string.Empty;
        }

        return _loc.Format(nameof(LocalizationService.SeenByCount), summary.AnonymousReadSeqs.Count(s => s >= message.RoomSeq));
    }

    /// <summary>Loads the read states of the newly opened active room once.</summary>
    public void OnActiveRoomChanged()
    {
        Guid roomId = _active.ActiveRoomId;
        if (roomId == _loadedRoomId)
        {
            return;
        }

        _load?.Cancel();
        _load?.Dispose();
        _load = null;
        _loadedRoomId = roomId;
        _lastResult = null;
        _latestOwnRoomSeq = null;
        this.ReadSummary = null;
        this.RefreshTypingLabel();
        ConversationRoomItem? room = _active.ActiveRoom;
        if (roomId == Guid.Empty || room is null || IsPresenceExcluded(room))
        {
            return;
        }

        _load = new CancellationTokenSource();
        _ = this.LoadAsync(roomId, _load.Token);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.TypingChanged -= this.OnTypingChanged;
        _source.ReadReceived -= this.OnReadReceived;
        if (_active is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged -= this.OnActiveContextChanged;
        }

        _load?.Cancel();
        _load?.Dispose();
        _expiryTimer?.Dispose();
    }

    private static bool IsPresenceExcluded(ConversationRoomItem room)
        => room.Section == WorkspaceSection.Omnichannel || room.IsOverseeReadOnly;

    private string? NameOf(Guid memberId)
        => _members().FirstOrDefault(m => m.MemberId == memberId)?.DisplayName;

    private void OnActiveContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(IActiveRoomContext.ActiveRoomId), StringComparison.Ordinal))
        {
            this.OnActiveRoomChanged();
        }
    }

    private void OnTypingChanged(Guid roomId, Guid memberId, bool isTyping)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _tracker.Observe(roomId, memberId, isTyping);
            this.RefreshTypingLabel();
            this.EnsureExpiryTimer();
        });

    private void OnReadReceived(Guid roomId, Guid memberId, long lastReadSeq)
        => _dispatcher.Post(() =>
        {
            RoomReadReceiptSummary? summary = this.ReadSummary;
            if (_disposed || summary is not { Enabled: true, IsAggregate: false } || roomId != _loadedRoomId)
            {
                return;
            }

            bool known = summary.MemberReadSeqs.TryGetValue(memberId, out long previous);
            long next = known ? Math.Max(previous, lastReadSeq) : lastReadSeq;
            if (known && next == previous)
            {
                return;
            }

            Dictionary<Guid, long> positions = new(summary.MemberReadSeqs)
            {
                [memberId] = next,
            };
            this.ReadSummary = summary with { MemberReadSeqs = positions };
            if (CrossesLatestOwn(_latestOwnRoomSeq, known ? previous : null, next))
            {
                this.RebuildActiveTimeline();
            }
        });

    private static bool CrossesLatestOwn(long? latestOwnRoomSeq, long? previousPosition, long newPosition)
        => latestOwnRoomSeq is not { } threshold
            || ((previousPosition ?? long.MinValue) < threshold && newPosition >= threshold);

    private async Task LoadAsync(Guid roomId, CancellationToken ct)
    {
        RoomReadReceiptSummary summary;
        try
        {
            summary = await _source.LoadReadStatesAsync(roomId, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            summary = RoomReadReceiptSummary.Disabled;
        }

        if (ct.IsCancellationRequested || _disposed || roomId != _loadedRoomId)
        {
            return;
        }

        this.ReadSummary = summary;
        this.RebuildActiveTimeline();
    }

    private async Task SendSafeAsync(Guid roomId, bool isTyping)
    {
        try
        {
            await _source.SendTypingAsync(roomId, isTyping, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Typing is an ephemeral best-effort signal; a failed send is never surfaced.
        }
    }

    private void RebuildActiveTimeline()
    {
        if (_active.ActiveRoom is { } room && room.RoomId == _loadedRoomId)
        {
            _rebuildTimeline(room);
        }
    }

    private void RefreshTypingLabel()
    {
        List<Guid> typers = _tracker.GetTypers(_active.ActiveRoomId);
        this.TypingLabel = typers.Count switch
        {
            0 => string.Empty,
            1 => _loc.Format(nameof(LocalizationService.TypingOne), this.NameOf(typers[0]) ?? string.Empty),
            2 => _loc.Format(nameof(LocalizationService.TypingTwo), this.NameOf(typers[0]) ?? string.Empty, this.NameOf(typers[1]) ?? string.Empty),
            _ => _loc.TypingMany,
        };
    }

    private void EnsureExpiryTimer()
    {
        _expiryTimer ??= _time.CreateTimer(
            _ => _dispatcher.Post(this.OnExpiryTick),
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    private void OnExpiryTick()
    {
        if (_disposed)
        {
            return;
        }

        _ = _tracker.Prune();
        this.RefreshTypingLabel();
        if (!_tracker.HasEntries)
        {
            _expiryTimer?.Dispose();
            _expiryTimer = null;
        }
    }
}
