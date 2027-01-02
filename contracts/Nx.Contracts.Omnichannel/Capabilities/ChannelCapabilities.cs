// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>
/// Immutable description of what one channel platform can do; equality is by <see cref="Kind"/> alone. A member that a row
/// does not set means the platform does not have that capability, except the limits <see cref="MaxTextChars"/> and
/// <see cref="ReplyWindow"/>: <see langword="null"/> there means no limit, so a platform that has one must set it.
/// <see cref="UnofficialInterface"/> must likewise be set by a platform without an official interface.
/// </summary>
public sealed record ChannelCapabilities
{
    private readonly int? _maxTextChars;
    private readonly ChannelAttachmentRule[] _attachments = [];
    private readonly TimeSpan? _replyWindow;
    private readonly string _homeCountry = string.Empty;

    /// <summary>Gets the platform.</summary>
    public required ChannelKind Kind { get; init; }

    /// <summary>Gets the recall capability, or <see langword="null"/> when the platform has no recall.</summary>
    public RecallCapability? Recall { get; init; }

    /// <summary>
    /// Gets the longest text of one message to a customer, a caption sent on its own included, in UTF-16 code units.
    /// <see langword="null"/> means Nx cuts off nothing for this platform: it does not mean unsupported, so a platform whose
    /// provider limits the length must set it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int? MaxTextChars
    {
        get => _maxTextChars;
        init
        {
            if (value is int cap && cap <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(this.MaxTextChars), value, "The text cap must be positive when set.");
            }

            _maxTextChars = value;
        }
    }

    /// <summary>Gets the outbound attachment rules; content types are unique (case-insensitive).</summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An attachment content type repeats.</exception>
    public IReadOnlyList<ChannelAttachmentRule> Attachments
    {
        get => _attachments;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(this.Attachments));
            ChannelAttachmentRule[] copy = new ChannelAttachmentRule[value.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                ChannelAttachmentRule rule = value[i];
                for (int j = 0; j < i; j++)
                {
                    if (string.Equals(copy[j].ContentType, rule.ContentType, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException("Attachment content types must be unique.", nameof(this.Attachments));
                    }
                }

                copy[i] = rule;
            }

            _attachments = copy;
        }
    }

    /// <summary>Gets how an account is linked to the provider.</summary>
    public required AccountLinking Linking { get; init; }

    /// <summary>Gets a value indicating whether the platform has multi-party conversations the account belongs to.</summary>
    public bool Groups { get; init; }

    /// <summary>Gets a value indicating whether the platform supports manual find-by-phone and friend requests.</summary>
    public bool FriendRequests { get; init; }

    /// <summary>Gets a value indicating whether the platform can sync conversation pin, mute and manual-unread markers.</summary>
    public bool ThreadMarkers { get; init; }

    /// <summary>Gets a value indicating whether the platform can address a named group member with an outbound @mention.</summary>
    public bool Mentions { get; init; }

    /// <summary>Gets which conversation kinds the provider can page older history for on demand.</summary>
    public ChannelHistoryPaging HistoryPaging { get; init; } = ChannelHistoryPaging.None;

    /// <summary>Gets which characters the provider's own account id may hold.</summary>
    public ExternalAccountIdFormat ExternalAccountIdFormat { get; init; }

    /// <summary>Gets a value indicating whether the platform is connected without an official interface, so the account can be locked for it.</summary>
    public bool UnofficialInterface { get; init; }

    /// <summary>
    /// Gets how long after the customer's last message a normal reply is accepted, or <see langword="null"/> when the platform has no such limit.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public TimeSpan? ReplyWindow
    {
        get => _replyWindow;
        init
        {
            if (value is TimeSpan window && window <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(this.ReplyWindow), value, "The reply window must be positive when set.");
            }

            _replyWindow = value;
        }
    }

    /// <summary>Gets a value indicating whether an account of the platform may be given an egress proxy.</summary>
    public bool EgressProxy { get; init; }

    /// <summary>Gets a value indicating whether a reply can quote a message of the conversation.</summary>
    public bool Quotes { get; init; }

    /// <summary>Gets a value indicating whether only a message with the provider's client message id too can be quoted.</summary>
    public bool QuoteNeedsCliMessageId { get; init; }

    /// <summary>
    /// Gets the two letters of the country the platform expects sign-ins from, or empty when it has no such expectation.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public string HomeCountry
    {
        get => _homeCountry;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(this.HomeCountry));
            _homeCountry = value;
        }
    }

    /// <summary>Gets a value indicating whether group polls of the platform are shown as polls and their results can be read.</summary>
    public bool Polls { get; init; }

    /// <summary>Gets a value indicating whether the friend requests an account receives are shown and can be answered.</summary>
    public bool ReceivedFriendRequests { get; init; }

    /// <summary>Gets a value indicating whether account profile, avatar, settings and active devices can be managed.</summary>
    public bool AccountProfileManagement { get; init; }

    /// <summary>Gets a value indicating whether provider-side conversation labels can be read and updated.</summary>
    public bool ProviderLabels { get; init; }

    /// <summary>Gets a value indicating whether provider-side quick messages can be listed and edited.</summary>
    public bool ProviderQuickMessages { get; init; }

    /// <summary>Gets a value indicating whether original-quality photos and album layouts can be sent.</summary>
    public bool OriginalPhoto { get; init; }

    /// <summary>Gets a value indicating whether video, link cards, contact/bank cards and message forwarding are supported.</summary>
    public bool RichVideoAndLinks { get; init; }

    /// <summary>Gets a value indicating whether stickers, sticker packs, Giphy and Tenor search are supported.</summary>
    public bool StickersAndGifs { get; init; }

    /// <summary>Gets a value indicating whether group creation, roster, roles, invite links, blocks and settings are supported.</summary>
    public bool GroupManagement { get; init; }

    /// <summary>Gets a value indicating whether group board notes, reminders and pinned items are supported.</summary>
    public bool GroupBoard { get; init; }

    /// <summary>Gets a value indicating whether creating, ending, adding options to and sharing polls are supported.</summary>
    public bool PollManagement { get; init; }

    /// <summary>Gets a value indicating whether conversation pin, mute, archive, auto-delete, hidden, history delete and sync are supported.</summary>
    public bool ConversationTools { get; init; }

    /// <summary>Gets a value indicating whether message pins, typing indicators and receipt/unread controls are supported.</summary>
    public bool MessagePinsAndReceipts { get; init; }

    /// <summary>Gets a value indicating whether friend directory, recommendations, aliases, blocking and profile/QR lookups are supported.</summary>
    public bool FriendDirectory { get; init; }

    /// <summary>Gets a value indicating whether VoIP call and reject signaling are supported.</summary>
    public bool VoipCalling { get; init; }

    /// <summary>Gets a value indicating whether provider product catalogues and products are supported.</summary>
    public bool CataloguesAndProducts { get; init; }

    /// <summary>Gets a value indicating whether provider reminders and auto-reply rules are supported.</summary>
    public bool RemindersAndAutoReply { get; init; }

    /// <summary>Capabilities of a kind with no table row: no recall, no cap, no attachments and no linking flow.</summary>
    /// <param name="kind">The kind with no row.</param>
    /// <returns>The empty capabilities.</returns>
    public static ChannelCapabilities Unsupported(ChannelKind kind)
        => new() { Kind = kind, Linking = AccountLinking.None };

    /// <summary>Gets whether the provider can page older history of a conversation of <paramref name="kind"/>.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <returns><see langword="true"/> when the matching paging flag is set; <see langword="false"/> for an undefined kind.</returns>
    public bool AcceptsHistoryPaging(ChannelConversationKind kind) => kind switch
    {
        ChannelConversationKind.Direct => (this.HistoryPaging & ChannelHistoryPaging.Direct) != 0,
        ChannelConversationKind.Group => (this.HistoryPaging & ChannelHistoryPaging.Group) != 0,
        _ => false,
    };

    /// <summary>Finds the attachment rule for <paramref name="contentType"/>, or <see langword="null"/> when it is not sendable.</summary>
    /// <param name="contentType">The content type to look up.</param>
    /// <returns>The rule, or <see langword="null"/>.</returns>
    public ChannelAttachmentRule? FindAttachment(string? contentType)
    {
        foreach (ChannelAttachmentRule rule in this.Attachments)
        {
            if (string.Equals(rule.ContentType, contentType, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool Equals(ChannelCapabilities? other) => other is not null && this.Kind == other.Kind;

    /// <inheritdoc />
    public override int GetHashCode() => this.Kind.GetHashCode();
}
