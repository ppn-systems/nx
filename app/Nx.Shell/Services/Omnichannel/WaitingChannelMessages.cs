// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Socket.Omnichannel;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Pushed messages of conversations that are not known yet: a few per conversation, of a few conversations, in memory
/// only. Not thread safe; <see cref="ChannelRoomStore"/> uses it under its lock.
/// </summary>
internal sealed class WaitingChannelMessages(TimeProvider time)
{
    /// <summary>The most messages kept for one conversation; the newest by sequence stay.</summary>
    internal const int PerConversation = 5;

    /// <summary>The most conversations messages are kept for; the one not written to for longest goes first.</summary>
    internal const int Conversations = 20;

    /// <summary>A message that waited longer than this is no news any more.</summary>
    internal static readonly TimeSpan NewsFor = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A message the platform dates this far back is history, not news. Wide, because this device's clock is compared
    /// with the platform's.
    /// </summary>
    internal static readonly TimeSpan HistoryAfter = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, Conversation> _conversations = [];
    private long _arrivals;

    /// <summary>A released message; a silent one is stored and notifies nobody.</summary>
    internal readonly record struct Released(ChannelMessageSnapshot Message, bool IsSilent);

    public IReadOnlyList<Guid> ConversationIds => [.. _conversations.Keys];

    public bool Has(Guid conversationId) => _conversations.ContainsKey(conversationId);

    public void Hold(ChannelMessageSnapshot push)
    {
        if (this.TryMerge(push))
        {
            return;
        }

        if (!_conversations.TryGetValue(push.ConversationId, out Conversation? conversation))
        {
            if (_conversations.Count >= Conversations)
            {
                _ = _conversations.Remove(_conversations.MinBy(static p => p.Value.LastArrival).Key);
            }

            conversation = new Conversation();
            _conversations[push.ConversationId] = conversation;
        }

        conversation.LastArrival = ++_arrivals;
        conversation.Messages[push.MessageId] = (push, time.GetTimestamp());
        if (conversation.Messages.Count > PerConversation)
        {
            _ = conversation.Messages.Remove(conversation.Messages.MinBy(static p => p.Value.Message.Seq).Key);
        }
    }

    /// <summary>
    /// Takes a newer state of a message that waits, which keeps the time it arrived; returns false when it does not
    /// wait. A recall is never undone.
    /// </summary>
    public bool TryMerge(ChannelMessageSnapshot push)
    {
        if (!_conversations.TryGetValue(push.ConversationId, out Conversation? conversation)
            || !conversation.Messages.TryGetValue(push.MessageId, out (ChannelMessageSnapshot Message, long Since) held))
        {
            return false;
        }

        if (push.ModSeq >= held.Message.ModSeq && (push.IsRecalled || !held.Message.IsRecalled))
        {
            conversation.Messages[push.MessageId] = (push, held.Since);
        }

        return true;
    }

    /// <summary>Returns what waits for the conversation in order of sequence, and forgets it.</summary>
    public IReadOnlyList<Released> Take(Guid conversationId)
        => _conversations.Remove(conversationId, out Conversation? conversation)
            ? [.. conversation.Messages.Values
                .OrderBy(static held => held.Message.Seq)
                .Select(held => new Released(held.Message, this.IsSilent(held.Message, held.Since)))]
            : [];

    // A row placed before the stored history has no positive sequence; it was never news.
    private bool IsSilent(ChannelMessageSnapshot message, long since)
        => message.IsRecalled
            || message.Seq <= 0
            || time.GetElapsedTime(since) > NewsFor
            || time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(message.CreatedAtUnixMs) > HistoryAfter;

    public void Forget(Guid conversationId) => _ = _conversations.Remove(conversationId);

    public void Clear() => _conversations.Clear();

    private sealed class Conversation
    {
        public Dictionary<Guid, (ChannelMessageSnapshot Message, long Since)> Messages { get; } = [];

        public long LastArrival { get; set; }
    }
}
