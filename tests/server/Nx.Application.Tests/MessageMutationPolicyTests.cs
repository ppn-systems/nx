// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Pure rule-table tests for <see cref="MessageMutationPolicy"/>.</summary>
public sealed class MessageMutationPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_window = TimeSpan.FromHours(24);
    private static readonly MemberId s_author = new(Guid.Parse("11111111-1111-7111-8111-111111111111"));
    private static readonly MemberId s_other = new(Guid.Parse("22222222-2222-7222-8222-222222222222"));

    private static MessageMutationSubject Subject(
        MessageKind kind = MessageKind.User,
        bool recalled = false,
        bool attachment = false,
        DateTimeOffset? expires = null,
        string? body = "old",
        TimeSpan? age = null)
        => new(s_author, kind, s_now - (age ?? TimeSpan.FromMinutes(1)), recalled ? s_now : null, expires, attachment, body);

    [Fact]
    public void DecideEdit_FullTable_MatchesExpected()
    {
        foreach (bool byAuthor in new[] { true, false })
        {
            foreach (MessageKind kind in new[] { MessageKind.User, MessageKind.System })
            {
                foreach (bool recalled in new[] { false, true })
                {
                    foreach (bool attachment in new[] { false, true })
                    {
                        foreach (int expiry in new[] { 0, 1, 2 })
                        {
                            foreach (bool sameBody in new[] { false, true })
                            {
                                DateTimeOffset? expires = expiry switch { 1 => s_now.AddMinutes(1), 2 => s_now, _ => null };
                                MessageMutationSubject subject = Subject(kind, recalled, attachment, expires);
                                MessageMutationStatus expected;
                                if (!byAuthor)
                                {
                                    expected = MessageMutationStatus.NotAuthor;
                                }
                                else if (kind != MessageKind.User || recalled || attachment || expiry == 2)
                                {
                                    expected = MessageMutationStatus.NotEditable;
                                }
                                else if (sameBody)
                                {
                                    expected = MessageMutationStatus.NoOp;
                                }
                                else
                                {
                                    expected = MessageMutationStatus.Updated;
                                }

                                MessageMutationDecision actual = MessageMutationPolicy.DecideEdit(
                                    subject, byAuthor ? s_author : s_other, sameBody ? "old" : "new", s_now);
                                Assert.Equal(expected, actual.Status);
                                Assert.False(actual.ModeratorRemoval);
                            }
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void DecideEdit_NotAuthorBeatsNotEditable()
        => Assert.Equal(
            MessageMutationStatus.NotAuthor,
            MessageMutationPolicy.DecideEdit(Subject(recalled: true), s_other, "new", s_now).Status);

    [Fact]
    public void DecideEdit_ExpiresAtEqualToNow_IsNotEditable()
        => Assert.Equal(
            MessageMutationStatus.NotEditable,
            MessageMutationPolicy.DecideEdit(Subject(expires: s_now), s_author, "new", s_now).Status);

    [Fact]
    public void DecideEdit_SameBody_IsNoOp()
        => Assert.Equal(
            MessageMutationStatus.NoOp,
            MessageMutationPolicy.DecideEdit(Subject(), s_author, "old", s_now).Status);

    [Fact]
    public void DecideEdit_NeverReturnsWindowExpiredOrModeratorRemoval()
    {
        foreach (MemberId actor in new[] { s_author, s_other })
        {
            MessageMutationDecision d = MessageMutationPolicy.DecideEdit(Subject(), actor, "new", s_now);
            Assert.NotEqual(MessageMutationStatus.WindowExpired, d.Status);
            Assert.False(d.ModeratorRemoval);
        }
    }

    [Fact]
    public void DecideRecall_FullTable_MatchesExpected()
    {
        TimeSpan[] ages = [TimeSpan.Zero, s_window, s_window + TimeSpan.FromTicks(1), s_window + TimeSpan.FromDays(30)];
        foreach (MessageKind kind in new[] { MessageKind.User, MessageKind.System })
        {
            foreach (bool recalled in new[] { false, true })
            {
                foreach (bool isAuthor in new[] { true, false })
                {
                    foreach (bool own in new[] { false, true })
                    {
                        foreach (bool others in new[] { false, true })
                        {
                            foreach (TimeSpan age in ages)
                            {
                                bool within = age <= s_window;
                                MessageMutationStatus expectedOutcome;
                                bool expectedModerator = false;
                                if (kind != MessageKind.User)
                                {
                                    expectedOutcome = MessageMutationStatus.NotEditable;
                                }
                                else if (recalled)
                                {
                                    expectedOutcome = MessageMutationStatus.NoOp;
                                }
                                else if (isAuthor)
                                {
                                    if ((own && within) || others)
                                    {
                                        expectedOutcome = MessageMutationStatus.Updated;
                                    }
                                    else
                                    {
                                        expectedOutcome = own ? MessageMutationStatus.WindowExpired : MessageMutationStatus.NotAuthor;
                                    }
                                }
                                else if (others)
                                {
                                    expectedOutcome = MessageMutationStatus.Updated;
                                    expectedModerator = true;
                                }
                                else
                                {
                                    expectedOutcome = MessageMutationStatus.NotAuthor;
                                }

                                MessageMutationDecision actual = MessageMutationPolicy.DecideRecall(
                                    Subject(kind, recalled, age: age), isAuthor ? s_author : s_other, own, others, s_window, s_now);
                                Assert.Equal(expectedOutcome, actual.Status);
                                Assert.Equal(expectedModerator, actual.ModeratorRemoval);
                            }
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void DecideRecall_SystemMessage_IsNotEditableEvenForModerator()
        => Assert.Equal(
            MessageMutationStatus.NotEditable,
            MessageMutationPolicy.DecideRecall(Subject(MessageKind.System), s_other, true, true, s_window, s_now).Status);

    [Fact]
    public void DecideRecall_AlreadyRecalled_IsNoOpEvenWithoutPermission()
        => Assert.Equal(
            MessageMutationStatus.NoOp,
            MessageMutationPolicy.DecideRecall(Subject(recalled: true), s_other, false, false, s_window, s_now).Status);

    [Fact]
    public void DecideRecall_AuthorAtExactWindow_IsAllowed()
    {
        MessageMutationDecision d = MessageMutationPolicy.DecideRecall(Subject(age: s_window), s_author, true, false, s_window, s_now);
        Assert.Equal(MessageMutationStatus.Updated, d.Status);
        Assert.False(d.ModeratorRemoval);
    }

    [Fact]
    public void DecideRecall_AuthorPastWindowWithOnlyOwnRight_IsWindowExpired()
        => Assert.Equal(
            MessageMutationStatus.WindowExpired,
            MessageMutationPolicy.DecideRecall(Subject(age: s_window + TimeSpan.FromTicks(1)), s_author, true, false, s_window, s_now).Status);

    [Fact]
    public void DecideRecall_AuthorPastWindowWithRemoveOthers_IsAllowedWithoutModeratorRemoval()
    {
        MessageMutationDecision d = MessageMutationPolicy.DecideRecall(Subject(age: s_window + TimeSpan.FromDays(1)), s_author, true, true, s_window, s_now);
        Assert.Equal(MessageMutationStatus.Updated, d.Status);
        Assert.False(d.ModeratorRemoval);
    }

    [Fact]
    public void DecideRecall_AuthorWithoutAnyRight_IsNotAuthor()
        => Assert.Equal(
            MessageMutationStatus.NotAuthor,
            MessageMutationPolicy.DecideRecall(Subject(), s_author, false, false, s_window, s_now).Status);

    [Fact]
    public void DecideRecall_ModeratorOnOthersMessage_IsAllowedWithModeratorRemoval()
    {
        MessageMutationDecision d = MessageMutationPolicy.DecideRecall(Subject(), s_other, false, true, s_window, s_now);
        Assert.Equal(MessageMutationStatus.Updated, d.Status);
        Assert.True(d.ModeratorRemoval);
    }

    [Fact]
    public void DecideRecall_OtherWithoutRemoveOthers_IsNotAuthor()
        => Assert.Equal(
            MessageMutationStatus.NotAuthor,
            MessageMutationPolicy.DecideRecall(Subject(), s_other, true, false, s_window, s_now).Status);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void CanAttemptRecall_TruthTable(bool own, bool others, bool expected)
        => Assert.Equal(expected, MessageMutationPolicy.CanAttemptRecall(own, others));
}
