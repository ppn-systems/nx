// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The messages only this device holds: which they are, when they expire and which of them are on disk. It never
/// sees a timeline; <see cref="RoomTimelines"/> puts their rows there.
/// </summary>
internal sealed class KeptMessages
{
    // Messages only this device holds, oldest first. They outlive every reload of the loaded rows.
    private readonly List<KeptMessage> _kept = [];
    private long _keptOrder;

    // Which kept messages are on disk, and how many file bytes each takes there.
    private readonly Dictionary<Guid, long> _persisted = [];

    // The messages whose first send has no answer yet, and those of them whose server copy came before it.
    private readonly HashSet<Guid> _inFlight = [];
    private readonly HashSet<Guid> _arrived = [];

    /// <summary>
    /// The largest file of a kept message that is written to disk. A larger one stays in memory only, and the disk
    /// keeps its text alone.
    /// </summary>
    public const long MaxPersistedFileBytes = 10L * 1024 * 1024;

    /// <summary>The most file bytes of all kept messages together that are written to disk.</summary>
    public const long MaxPersistedTotalBytes = 50L * 1024 * 1024;

    /// <summary>The clock that ends kept messages of disappearing rooms.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>A message is held or changed, and should survive a restart.</summary>
    public event Action<KeptMessage>? Held;

    /// <summary>A message is no longer held.</summary>
    public event Action<KeptMessage>? Released;

    /// <summary>The held messages, oldest first.</summary>
    public IReadOnlyList<KeptMessage> Entries => _kept;

    /// <summary>
    /// Holds a message from the moment it is sent, so that it shows and survives a restart before any answer. Its
    /// row has no end while the send runs: the server has no copy that could end yet.
    /// </summary>
    /// <returns>The row to show.</returns>
    public ChatMessageItem Begin(OutgoingMessage message, ChatMessageItem result, int disappearingSeconds)
    {
        _ = _inFlight.Add(message.ClientMessageId);
        return this.Hold(message, result, disappearingSeconds);
    }

    /// <summary>The first send of a message was answered or lost.</summary>
    /// <returns>Whether it was still held as being sent, and whether its server copy had come already.</returns>
    public (bool IsFirst, bool HasArrived) Answered(Guid clientMessageId)
        => (_inFlight.Remove(clientMessageId), _arrived.Remove(clientMessageId));

    /// <summary>The server's copy of a message came: the one held here is done.</summary>
    public void Arrived(Guid clientMessageId)
    {
        if (_inFlight.Contains(clientMessageId))
        {
            _ = _arrived.Add(clientMessageId);
        }

        this.Drop(clientMessageId);
    }

    /// <summary>
    /// Holds the message of a send that did not reach the server, or takes the new state of one held already.
    /// </summary>
    /// <returns>The row to show.</returns>
    public ChatMessageItem Hold(OutgoingMessage message, ChatMessageItem result, int disappearingSeconds)
    {
        ChatMessageItem row;
        int idx = this.IndexOf(message.ClientMessageId);
        if (idx < 0)
        {
            row = result with
            {
                MessageId = message.ClientMessageId,
                ClientMessageId = message.ClientMessageId,
                RoomSeq = 0,
                IsKept = true,
            };
            long expires = disappearingSeconds > 0 ? row.CreatedAtUtc.AddSeconds(disappearingSeconds).ToUnixTimeMilliseconds() : 0;
            row = row with { ExpiresAtUtc = _inFlight.Contains(message.ClientMessageId) ? null : EndAt(expires) };
            _kept.Add(new KeptMessage(message, row, ++_keptOrder, expires));
            idx = _kept.Count - 1;
        }
        else
        {
            // Another attempt changes what became of the message, never what it says or when it was written.
            row = _kept[idx].Row with
            {
                DeliveryState = result.DeliveryState,
                IsRefusalTransient = result.IsRefusalTransient,
                FailureReason = result.FailureReason,
                ExpiresAtUtc = EndAt(_kept[idx].ExpiresAtUnixMs),
            };
            _kept[idx] = _kept[idx] with { Row = row };
        }

        this.Persist(_kept[idx]);
        return row;
    }

    /// <summary>
    /// Whether an entry read back from disk may be taken: not when it is held already, nor when it has expired, which
    /// releases it.
    /// </summary>
    public bool Admits(KeptMessage entry)
    {
        _keptOrder = Math.Max(_keptOrder, entry.Order);
        if (this.Contains(entry.Message.ClientMessageId))
        {
            return false;
        }

        if (this.HasExpired(entry))
        {
            this.Released?.Invoke(entry);
            return false;
        }

        return true;
    }

    /// <summary>Releases an entry read back from disk whose message the server has already.</summary>
    public void Discard(KeptMessage entry) => this.Released?.Invoke(entry);

    /// <summary>Holds an admitted entry again. A send that was running when it was written has no answer.</summary>
    /// <returns>Its row.</returns>
    public ChatMessageItem TakeBack(KeptMessage entry)
    {
        KeptMessage restored = WithImageBytes(entry, entry.Message.File is { } file ? file.Data : null);
        restored = restored with { Row = restored.Row with { ExpiresAtUtc = EndAt(restored.ExpiresAtUnixMs) } };
        if (restored.Row.DeliveryState == MessageDeliveryState.Sending)
        {
            restored = restored with { Row = restored.Row with { DeliveryState = MessageDeliveryState.NotConfirmed } };
        }

        _persisted[restored.Message.ClientMessageId] = restored.Message.File?.Data.LongLength ?? 0;
        _kept.Add(restored);
        return restored.Row;
    }

    public bool Contains(Guid clientMessageId) => this.IndexOf(clientMessageId) >= 0;

    public bool HasAny(Guid roomId) => _kept.Exists(k => k.Message.RoomId == roomId);

    /// <summary>The room of a kept message, or <see cref="Guid.Empty"/>.</summary>
    public Guid RoomOf(Guid clientMessageId)
        => this.IndexOf(clientMessageId) is int idx && idx >= 0 ? _kept[idx].Message.RoomId : Guid.Empty;

    /// <summary>Marks a kept message as being sent. <see langword="false"/> when there is none or it is being sent already.</summary>
    public bool TryMarkSending(Guid clientMessageId, out OutgoingMessage? message, out ChatMessageItem? row)
    {
        int idx = this.IndexOf(clientMessageId);
        if (idx < 0 || _kept[idx].Row.DeliveryState == MessageDeliveryState.Sending)
        {
            message = null;
            row = null;
            return false;
        }

        message = _kept[idx].Message;
        row = _kept[idx].Row with { DeliveryState = MessageDeliveryState.Sending };
        _kept[idx] = _kept[idx] with { Row = row };
        return true;
    }

    /// <summary>Drops every message held for a room.</summary>
    public void DropRoom(Guid roomId) => this.Release(k => k.Message.RoomId == roomId);

    public void Drop(Guid clientMessageId) => this.Release(k => k.Message.ClientMessageId == clientMessageId);

    /// <summary>Drops the held messages whose server copy is among <paramref name="rows"/>.</summary>
    public void DropArrivedIn(IReadOnlyList<ChatMessageItem> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ClientMessageId != Guid.Empty)
            {
                this.Arrived(rows[i].ClientMessageId);
            }
        }
    }

    /// <summary>The held messages of disappearing rooms whose time is up: each ends when the stored one would.</summary>
    /// <remarks>Its time counts from the press. One whose first send is running is not among them until that ends.</remarks>
    public IReadOnlyList<KeptMessage> Expired()
        => _kept.FindAll(k => this.HasExpired(k) && !_inFlight.Contains(k.Message.ClientMessageId));

    private static DateTimeOffset? EndAt(long unixMs) => unixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs) : null;

    private bool HasExpired(KeptMessage entry)
        => entry.ExpiresAtUnixMs > 0 && entry.ExpiresAtUnixMs <= this.Time.GetUtcNow().ToUnixTimeMilliseconds();

    // Within the limits only. The preview's picture repeats the file, so it is not written twice.
    private void Persist(KeptMessage entry)
    {
        Guid clientMessageId = entry.Message.ClientMessageId;
        long size = entry.Message.File?.Data.LongLength ?? 0;
        long others = 0;
        foreach (KeyValuePair<Guid, long> pair in _persisted)
        {
            if (pair.Key != clientMessageId)
            {
                others += pair.Value;
            }
        }

        if (size > MaxPersistedFileBytes || (size > 0 && others + size > MaxPersistedTotalBytes))
        {
            if (!string.IsNullOrWhiteSpace(entry.Message.Body))
            {
                _persisted[clientMessageId] = 0;
                this.Held?.Invoke(TextAlone(entry));
            }

            return;
        }

        _persisted[clientMessageId] = size;
        this.Held?.Invoke(entry.Message.File is null ? entry : WithImageBytes(entry, null));
    }

    // Read back after a restart, this can be copied or removed and never sent: it is not the message the member sent.
    private static KeptMessage TextAlone(KeptMessage entry)
        => entry with
        {
            Message = entry.Message with { File = null, Preview = null },
            Row = entry.Row with
            {
                Attachment = null,
                DeliveryState = MessageDeliveryState.Failed,
                IsRefusalTransient = false,
                FailureReason = MessageFailureReason.None,
            },
        };

    private static KeptMessage WithImageBytes(KeptMessage entry, byte[]? data)
    {
        ChatAttachmentPreview? Picture(ChatAttachmentPreview? preview)
            => preview is { IsImage: true } && entry.Message.File is not null ? preview with { ImageBytes = data } : preview;

        return entry with
        {
            Message = entry.Message with { Preview = Picture(entry.Message.Preview) },
            Row = entry.Row with { Attachment = Picture(entry.Row.Attachment) },
        };
    }

    private void Release(Predicate<KeptMessage> match)
    {
        for (int i = _kept.Count - 1; i >= 0; i--)
        {
            KeptMessage entry = _kept[i];
            if (match(entry))
            {
                _kept.RemoveAt(i);
                _ = _persisted.Remove(entry.Message.ClientMessageId);
                _ = _inFlight.Remove(entry.Message.ClientMessageId);
                this.Released?.Invoke(entry);
            }
        }
    }

    private int IndexOf(Guid clientMessageId) => _kept.FindIndex(k => k.Message.ClientMessageId == clientMessageId);
}
