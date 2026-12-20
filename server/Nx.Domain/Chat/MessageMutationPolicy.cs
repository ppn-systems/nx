// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>Result of a message edit or recall decision.</summary>
public enum MessageMutationOutcome : byte
{
    /// <summary>The mutation may be written.</summary>
    Allowed = 0,

    /// <summary>The mutation changes nothing.</summary>
    NoOp = 1,

    /// <summary>The actor may not mutate the message.</summary>
    NotAuthor = 2,

    /// <summary>The message state does not permit the mutation.</summary>
    NotEditable = 3,

    /// <summary>The author recall window has elapsed.</summary>
    WindowExpired = 4,
}

/// <summary>Message state the mutation policy decides on.</summary>
/// <param name="SenderId">Message author.</param>
/// <param name="Kind">Message kind.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="RecalledAt">Recall time, or <see langword="null"/> when not recalled.</param>
/// <param name="ExpiresAt">Expiry time, or <see langword="null"/> when the message does not expire.</param>
/// <param name="HasAttachment">Whether the message carries an attachment.</param>
/// <param name="Body">Current body, or <see langword="null"/> when absent.</param>
public readonly record struct MessageMutationSubject(
    MemberId SenderId,
    MessageKind Kind,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RecalledAt,
    DateTimeOffset? ExpiresAt,
    bool HasAttachment,
    string? Body);

/// <summary>Decision returned by <see cref="MessageMutationPolicy"/>.</summary>
/// <param name="Outcome">Decision outcome.</param>
/// <param name="ModeratorRemoval">True only for an allowed recall of another member's message.</param>
public readonly record struct MessageMutationDecision(MessageMutationOutcome Outcome, bool ModeratorRemoval);

/// <summary>Pure rules for who may edit or recall a message and in which message state.</summary>
public static class MessageMutationPolicy
{
    /// <summary>Decides an edit: only the author may edit an unrecalled, unexpired, attachment-free user message.</summary>
    /// <param name="subject">Locked message state.</param>
    /// <param name="actor">Acting member.</param>
    /// <param name="newBody">Requested body.</param>
    /// <param name="nowUtc">Current time.</param>
    /// <returns>The decision.</returns>
    public static MessageMutationDecision DecideEdit(MessageMutationSubject subject, MemberId actor, string newBody, DateTimeOffset nowUtc)
    {
        if (subject.SenderId != actor)
        {
            return new MessageMutationDecision(MessageMutationOutcome.NotAuthor, false);
        }

        if (subject.Kind != MessageKind.User
            || subject.RecalledAt is not null
            || subject.HasAttachment
            || (subject.ExpiresAt is { } expires && expires <= nowUtc))
        {
            return new MessageMutationDecision(MessageMutationOutcome.NotEditable, false);
        }

        return string.Equals(subject.Body, newBody, StringComparison.Ordinal)
            ? new MessageMutationDecision(MessageMutationOutcome.NoOp, false)
            : new MessageMutationDecision(MessageMutationOutcome.Allowed, false);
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
            return new MessageMutationDecision(MessageMutationOutcome.NotEditable, false);
        }

        if (subject.RecalledAt is not null)
        {
            return new MessageMutationDecision(MessageMutationOutcome.NoOp, false);
        }

        if (subject.SenderId == actor)
        {
            bool withinWindow = nowUtc - subject.CreatedAt <= authorWindow;
            if ((canRecallOwn && withinWindow) || canRemoveOthers)
            {
                return new MessageMutationDecision(MessageMutationOutcome.Allowed, false);
            }

            return new MessageMutationDecision(
                canRecallOwn ? MessageMutationOutcome.WindowExpired : MessageMutationOutcome.NotAuthor,
                false);
        }

        return canRemoveOthers
            ? new MessageMutationDecision(MessageMutationOutcome.Allowed, true)
            : new MessageMutationDecision(MessageMutationOutcome.NotAuthor, false);
    }

    /// <summary>Application pre-gate: whether the actor holds any right that could allow a recall.</summary>
    /// <param name="canRecallOwn">Own-recall right.</param>
    /// <param name="canRemoveOthers">Remove-others right.</param>
    /// <returns><see langword="true"/> when a recall may be attempted.</returns>
    public static bool CanAttemptRecall(bool canRecallOwn, bool canRemoveOthers) => canRecallOwn || canRemoveOthers;
}
