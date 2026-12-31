// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>Message state the mutation policy decides on.</summary>
/// <param name="SenderId">Message author.</param>
/// <param name="Kind">Message kind.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="RecalledAt">Recall time, or <see langword="null"/> when not recalled.</param>
/// <param name="ExpiresAt">Expiry time, or <see langword="null"/> when the message does not expire.</param>
/// <param name="HasAttachment">Whether the message carries an attachment.</param>
/// <param name="Body">Current body, or <see langword="null"/> when absent.</param>
/// <param name="HasPoll">Whether the message is a poll.</param>
/// <param name="IsPictureRemoved">Whether an administrator removed the picture of the message.</param>
public readonly record struct MessageMutationSubject(
    MemberId SenderId,
    MessageKind Kind,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RecalledAt,
    DateTimeOffset? ExpiresAt,
    bool HasAttachment,
    string? Body,
    bool HasPoll = false,
    bool IsPictureRemoved = false);

/// <summary>Decision returned by <see cref="MessageMutationPolicy"/>.</summary>
/// <param name="Status">Decision status; <see cref="MessageMutationStatus.Updated"/> means the write may proceed.</param>
/// <param name="ModeratorRemoval">True only for an allowed recall of another member's message.</param>
public readonly record struct MessageMutationDecision(MessageMutationStatus Status, bool ModeratorRemoval);

/// <summary>Pure rules for who may edit or recall a message and in which message state.</summary>
public static class MessageMutationPolicy
{
    /// <summary>Decides an edit: only the author may edit an unrecalled, unexpired, attachment-free user message that is no poll: editing a question after votes changes what people voted for. A message whose picture was removed stays as it was sent with it.</summary>
    /// <param name="subject">Locked message state.</param>
    /// <param name="actor">Acting member.</param>
    /// <param name="newBody">Requested body.</param>
    /// <param name="nowUtc">Current time.</param>
    /// <returns>The decision.</returns>
    public static MessageMutationDecision DecideEdit(MessageMutationSubject subject, MemberId actor, string newBody, DateTimeOffset nowUtc)
    {
        if (subject.SenderId != actor)
        {
            return new MessageMutationDecision(MessageMutationStatus.NotAuthor, false);
        }

        if (subject.Kind != MessageKind.User
            || subject.RecalledAt is not null
            || subject.HasAttachment
            || subject.IsPictureRemoved
            || subject.HasPoll
            || (subject.ExpiresAt is { } expires && expires <= nowUtc))
        {
            return new MessageMutationDecision(MessageMutationStatus.NotEditable, false);
        }

        return string.Equals(subject.Body, newBody, StringComparison.Ordinal)
            ? new MessageMutationDecision(MessageMutationStatus.NoOp, false)
            : new MessageMutationDecision(MessageMutationStatus.Updated, false);
    }

    /// <summary>Decides a recall using the author window and the capability flags.</summary>
    /// <param name="subject">Locked message state.</param>
    /// <param name="actor">Acting member.</param>
    /// <param name="canRecallOwn">Whether the actor may recall their own message.</param>
    /// <param name="canRemoveOthers">Whether the actor may remove other members' messages.</param>
    /// <param name="authorWindow">Author recall window (inclusive).</param>
    /// <param name="nowUtc">Current time.</param>
    /// <returns>The decision.</returns>
    public static MessageMutationDecision DecideRecall(
        MessageMutationSubject subject,
        MemberId actor,
        bool canRecallOwn,
        bool canRemoveOthers,
        TimeSpan authorWindow,
        DateTimeOffset nowUtc)
    {
        if (subject.Kind != MessageKind.User)
        {
            return new MessageMutationDecision(MessageMutationStatus.NotEditable, false);
        }

        if (subject.RecalledAt is not null)
        {
            return new MessageMutationDecision(MessageMutationStatus.NoOp, false);
        }

        if (subject.SenderId == actor)
        {
            bool withinWindow = nowUtc - subject.CreatedAt <= authorWindow;
            if ((canRecallOwn && withinWindow) || canRemoveOthers)
            {
                return new MessageMutationDecision(MessageMutationStatus.Updated, false);
            }

            return new MessageMutationDecision(
                canRecallOwn ? MessageMutationStatus.WindowExpired : MessageMutationStatus.NotAuthor,
                false);
        }

        return canRemoveOthers
            ? new MessageMutationDecision(MessageMutationStatus.Updated, true)
            : new MessageMutationDecision(MessageMutationStatus.NotAuthor, false);
    }

    /// <summary>Application pre-gate: whether the actor holds any right that could allow a recall.</summary>
    /// <param name="canRecallOwn">Own-recall right.</param>
    /// <param name="canRemoveOthers">Remove-others right.</param>
    /// <returns><see langword="true"/> when a recall may be attempted.</returns>
    public static bool CanAttemptRecall(bool canRecallOwn, bool canRemoveOthers) => canRecallOwn || canRemoveOthers;
}
