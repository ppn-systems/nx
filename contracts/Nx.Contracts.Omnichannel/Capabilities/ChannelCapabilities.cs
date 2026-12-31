// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>Immutable description of what one channel platform can do; equality is by <see cref="Kind"/> alone.</summary>
public sealed record ChannelCapabilities
{
    /// <summary>Initializes the capabilities of one platform.</summary>
    /// <param name="kind">The platform.</param>
    /// <param name="recall">Recall capability, or <see langword="null"/> when the platform has no recall.</param>
    /// <param name="maxTextChars">Longest caption sent as its own text part, or <see langword="null"/> for no cap.</param>
    /// <param name="attachments">Outbound attachment rules; content types must be unique (case-insensitive).</param>
    /// <param name="linking">How an account is linked to the provider.</param>
    /// <param name="groups">Whether the platform has multi-party conversations the account belongs to.</param>
    /// <param name="friendRequests">Whether the platform supports manual find-by-phone and friend requests.</param>
    /// <param name="threadMarkers">Whether the platform can sync conversation pin, mute and manual-unread markers.</param>
    /// <param name="mentions">Whether the platform can address a named group member with an outbound @mention.</param>
    /// <param name="historyPaging">Which conversation kinds the provider can page older history for on demand.</param>
    /// <param name="externalAccountIdFormat">Which characters the provider's own account id may hold.</param>
    /// <param name="unofficialInterface">Whether the platform is connected without an official interface, so the account can be locked for it.</param>
    /// <param name="replyWindow">
    /// How long after the customer's last message the provider accepts a normal reply, or <see langword="null"/> when it has no such limit.
    /// </param>
    /// <param name="egressProxy">Whether the connector of the platform can send its traffic through a proxy of the account.</param>
    /// <param name="quotes">Whether a reply can quote a message of the conversation.</param>
    /// <param name="quoteNeedsCliMessageId">Whether a quote names the message by its client message id as well as its message id.</param>
    /// <param name="homeCountry">
    /// Two letters of the country the platform expects sign-ins from, or empty when it has no such expectation.
    /// </param>
    /// <param name="polls">Whether group polls of the platform are shown as polls and their results can be read.</param>
    /// <param name="receivedFriendRequests">Whether the friend requests an account receives are shown and can be answered.</param>
    /// <exception cref="ArgumentNullException"><paramref name="attachments"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An attachment content type repeats.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTextChars"/> is not positive, or <paramref name="replyWindow"/> is.</exception>
    public ChannelCapabilities(
        ChannelKind kind,
        RecallCapability? recall,
        int? maxTextChars,
        IReadOnlyList<ChannelAttachmentRule> attachments,
        AccountLinking linking,
        bool groups,
        bool friendRequests,
        bool threadMarkers,
        bool mentions,
        ChannelHistoryPaging historyPaging,
        ExternalAccountIdFormat externalAccountIdFormat,
        bool unofficialInterface,
        TimeSpan? replyWindow = null,
        bool egressProxy = false,
        bool quotes = false,
        bool quoteNeedsCliMessageId = false,
        string homeCountry = "",
        bool polls = false,
        bool receivedFriendRequests = false)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(homeCountry);
        if (maxTextChars is int cap && cap <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTextChars), maxTextChars, "The text cap must be positive when set.");
        }

        if (replyWindow is TimeSpan window && window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(replyWindow), replyWindow, "The reply window must be positive when set.");
        }

        ChannelAttachmentRule[] copy = new ChannelAttachmentRule[attachments.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            ChannelAttachmentRule rule = attachments[i];
            for (int j = 0; j < i; j++)
            {
                if (string.Equals(copy[j].ContentType, rule.ContentType, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Attachment content types must be unique.", nameof(attachments));
                }
            }

            copy[i] = rule;
        }

        this.Kind = kind;
        this.Recall = recall;
        this.MaxTextChars = maxTextChars;
        this.Attachments = copy;
        this.Linking = linking;
        this.Groups = groups;
        this.FriendRequests = friendRequests;
        this.ThreadMarkers = threadMarkers;
        this.Mentions = mentions;
        this.HistoryPaging = historyPaging;
        this.ExternalAccountIdFormat = externalAccountIdFormat;
        this.UnofficialInterface = unofficialInterface;
        this.ReplyWindow = replyWindow;
        this.EgressProxy = egressProxy;
        this.Quotes = quotes;
        this.QuoteNeedsCliMessageId = quoteNeedsCliMessageId;
        this.HomeCountry = homeCountry;
        this.Polls = polls;
        this.ReceivedFriendRequests = receivedFriendRequests;
    }

    /// <summary>Gets the platform.</summary>
    public ChannelKind Kind { get; }

    /// <summary>Gets the recall capability, or <see langword="null"/> when the platform has no recall.</summary>
    public RecallCapability? Recall { get; }

    /// <summary>
    /// Gets the longest text of one message to a customer, a caption sent on its own included, in UTF-16 code units, or
    /// <see langword="null"/> for no cap of the platform's own.
    /// </summary>
    public int? MaxTextChars { get; }

    /// <summary>Gets the outbound attachment rules.</summary>
    public IReadOnlyList<ChannelAttachmentRule> Attachments { get; }

    /// <summary>Gets how an account is linked to the provider.</summary>
    public AccountLinking Linking { get; }

    /// <summary>Gets a value indicating whether the platform has multi-party conversations the account belongs to.</summary>
    public bool Groups { get; }

    /// <summary>Gets a value indicating whether the platform supports manual find-by-phone and friend requests.</summary>
    public bool FriendRequests { get; }

    /// <summary>Gets a value indicating whether the platform can sync conversation pin, mute and manual-unread markers.</summary>
    public bool ThreadMarkers { get; }

    /// <summary>Gets a value indicating whether the platform can address a named group member with an outbound @mention.</summary>
    public bool Mentions { get; }

    /// <summary>Gets which conversation kinds the provider can page older history for on demand.</summary>
    public ChannelHistoryPaging HistoryPaging { get; }

    /// <summary>Gets which characters the provider's own account id may hold.</summary>
    public ExternalAccountIdFormat ExternalAccountIdFormat { get; }

    /// <summary>Gets a value indicating whether the platform is connected without an official interface.</summary>
    public bool UnofficialInterface { get; }

    /// <summary>
    /// Gets how long after the customer's last message a normal reply is accepted, or <see langword="null"/> when the platform has no such limit.
    /// </summary>
    public TimeSpan? ReplyWindow { get; }

    /// <summary>Gets a value indicating whether an account of the platform may be given an egress proxy.</summary>
    public bool EgressProxy { get; }

    /// <summary>Gets a value indicating whether a reply can quote a message of the conversation.</summary>
    public bool Quotes { get; }

    /// <summary>Gets a value indicating whether only a message with the provider's client message id too can be quoted.</summary>
    public bool QuoteNeedsCliMessageId { get; }

    /// <summary>
    /// Gets the two letters of the country the platform expects sign-ins from, or empty when it has no such expectation.
    /// </summary>
    public string HomeCountry { get; }

    /// <summary>Gets a value indicating whether group polls of the platform are shown as polls and their results can be read.</summary>
    public bool Polls { get; }

    /// <summary>Gets a value indicating whether the friend requests an account receives are shown and can be answered.</summary>
    public bool ReceivedFriendRequests { get; }

    /// <summary>Capabilities of a kind with no table row: no recall, no cap, no attachments and no linking flow.</summary>
    /// <param name="kind">The kind with no row.</param>
    /// <returns>The empty capabilities.</returns>
    public static ChannelCapabilities Unsupported(ChannelKind kind)
        => new(kind, null, null, [], AccountLinking.None, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false);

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
