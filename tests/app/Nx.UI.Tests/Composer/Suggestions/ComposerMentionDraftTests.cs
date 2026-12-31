// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Xunit;

namespace Nx.UI.Tests.Composer.Suggestions;

public sealed class ComposerMentionDraftTests
{
    private static ComposerMentionDraft Picked(string text, int at, string uid, string name, out string newText, out int caret)
    {
        ComposerMentionDraft draft = new();
        draft.Reset(text);
        Assert.True(draft.TryPick(text, at, text.Length, uid, name, out newText, out caret));
        return draft;
    }

    [Fact]
    public void Pick_InsertsTheTokenAndRecordsTheSpan()
    {
        ComposerMentionDraft draft = Picked("xin chào @Lan", 9, "u1", "Lan", out string text, out int caret);

        Assert.Equal("xin chào @Lan ", text);
        Assert.Equal(14, caret);
        Assert.Equal(1, draft.Count);
        ChannelMentionWire wire = Assert.Single(draft.Resolve(text));
        Assert.Equal(9, wire.Offset);
        Assert.Equal(4, wire.Length);
        Assert.Equal("u1", wire.ProviderUserId);
    }

    [Fact]
    public void Pick_IsRefusedAtTheLimit_InsideASpan_ForBlankIds_AndForAnOverlongId()
    {
        ComposerMentionDraft draft = Picked("@A", 0, "u1", "A", out string text, out _);
        string before = text;

        Assert.False(draft.TryPick(text, 0, 1, "u2", "B", out _, out _));
        Assert.False(draft.TryPick("@", 0, 1, " ", "B", out _, out _));
        Assert.False(draft.TryPick("@", 0, 1, "u", "  ", out _, out _));
        Assert.False(draft.TryPick("@", 0, 1, new string('x', ChannelMentionWire.MaxProviderUserIdLength + 1), "B", out _, out _));
        Assert.False(draft.TryPick("x", 0, 1, "u", "B", out _, out _));
        Assert.Equal(1, draft.Count);
        Assert.Equal(before, text);

        ComposerMentionDraft full = new();
        string body = string.Empty;
        for (int i = 0; i < ComposerLimits.MaxChannelMentions; i++)
        {
            string typed = body + "@";
            full.OnTextChanged(typed);
            Assert.True(full.TryPick(typed, body.Length, typed.Length, "u" + i, "N" + i, out body, out _));
        }

        Assert.Equal(ComposerLimits.MaxChannelMentions, full.Count);
        string over = body + "@";
        full.OnTextChanged(over);
        Assert.False(full.TryPick(over, body.Length, over.Length, "extra", "Extra", out _, out _));
    }

    [Fact]
    public void Edit_BeforeTheSpan_ShiftsIt()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out string text, out _);
        draft.OnTextChanged("ab" + text);

        Assert.Equal(2, Assert.Single(draft.Resolve("ab" + text)).Offset);
    }

    [Fact]
    public void Edit_InsideTheSpan_DropsIt()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out _, out _);
        draft.OnTextChanged("@Lxan ");

        Assert.Equal(0, draft.Count);
        Assert.Empty(draft.Resolve("@Lxan "));
    }

    [Fact]
    public void Edit_AtTheSpanEnd_KeepsIt()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out string text, out _);
        draft.OnTextChanged(text + "x");

        Assert.Equal(1, draft.Count);
        Assert.Equal(0, Assert.Single(draft.Resolve(text + "x")).Offset);
    }

    [Fact]
    public void Edit_AtTheSpanStart_ShiftsIt()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out string text, out _);
        draft.OnTextChanged("x" + text);

        Assert.Equal(1, Assert.Single(draft.Resolve("x" + text)).Offset);
    }

    [Fact]
    public void Edit_ThatDeletesTheWholeSpan_DropsIt()
    {
        ComposerMentionDraft draft = Picked("hi @Lan", 3, "u1", "Lan", out _, out _);
        draft.OnTextChanged("hi ");

        Assert.Equal(0, draft.Count);
    }

    [Fact]
    public void Edit_AfterTheSpan_LeavesItAlone()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out string text, out _);
        draft.OnTextChanged(text + "xin chào");

        Assert.Equal(0, Assert.Single(draft.Resolve(text + "xin chào")).Offset);
    }

    [Fact]
    public void Edit_ThatTouchesOneOfTwoSpans_DropsOnlyThatOne()
    {
        ComposerMentionDraft draft = new();
        draft.OnTextChanged("@");
        Assert.True(draft.TryPick("@", 0, 1, "u1", "An", out string first, out _));
        string typed = first + "@";
        draft.OnTextChanged(typed);
        Assert.True(draft.TryPick(typed, first.Length, typed.Length, "u2", "Bo", out string both, out _));
        Assert.Equal(2, draft.Count);

        string edited = both.Replace("@Bo", "@Bx", StringComparison.Ordinal);
        draft.OnTextChanged(edited);

        ChannelMentionWire wire = Assert.Single(draft.Resolve(edited));
        Assert.Equal("u1", wire.ProviderUserId);
        Assert.Equal(0, wire.Offset);
    }

    [Fact]
    public void Resolve_WhenBodyUnchanged_ReturnsVerbatimSpans()
    {
        ComposerMentionDraft draft = Picked("chào @Lan", 5, "uid-9", "Lan", out string text, out _);

        ChannelMentionWire wire = Assert.Single(draft.Resolve(text));
        Assert.Equal("uid-9", wire.ProviderUserId);
        Assert.Equal(5, wire.Offset);
        Assert.Equal(4, wire.Length);
    }

    [Fact]
    public void Resolve_AfterTrimAndNfc_ReAnchorsToTheFinalBody()
    {
        string nfd = "Nguye\u0302\u0303n"; // Nguyễn, decomposed
        ComposerMentionDraft draft = Picked("   @", 3, "u1", nfd, out string text, out _);
        string finalBody = text.Trim().Normalize(System.Text.NormalizationForm.FormC);

        ChannelMentionWire wire = Assert.Single(draft.Resolve(finalBody));
        Assert.Equal(0, wire.Offset);
        Assert.Equal("@Nguyễn".Length, wire.Length);
        Assert.Equal("@Nguyễn", finalBody.Substring(wire.Offset, wire.Length));
    }

    [Fact]
    public void Resolve_DropsASpanWhoseTokenIsGone()
    {
        ComposerMentionDraft draft = Picked("@Lan", 0, "u1", "Lan", out _, out _);

        Assert.Empty(draft.Resolve("hello"));
    }

    [Fact]
    public void Resolve_CountsUtf16Units()
    {
        ComposerMentionDraft draft = Picked("😀 @Lan", 3, "u1", "Lan", out string text, out _);

        ChannelMentionWire wire = Assert.Single(draft.Resolve(text));
        Assert.Equal(3, wire.Offset);
        Assert.Equal(text.IndexOf("@Lan", StringComparison.Ordinal), wire.Offset);
    }

    [Fact]
    public void Resolve_NeverReturnsMoreThanTheLimit()
    {
        ComposerMentionDraft draft = new();
        string body = string.Empty;
        for (int i = 0; i < ComposerLimits.MaxChannelMentions; i++)
        {
            string typed = body + "@";
            draft.OnTextChanged(typed);
            Assert.True(draft.TryPick(typed, body.Length, typed.Length, "u" + i, "N" + i, out body, out _));
        }

        ChannelMentionWire[] wires = draft.Resolve(body);
        Assert.Equal(ComposerLimits.MaxChannelMentions, wires.Length);
        for (int i = 1; i < wires.Length; i++)
        {
            Assert.True(wires[i].Offset >= wires[i - 1].Offset + wires[i - 1].Length);
        }
    }

    [Fact]
    public void PickThenTheEchoedTextChange_IsANoOp()
    {
        ComposerMentionDraft draft = Picked("@La", 0, "u1", "Lan", out string text, out _);
        draft.OnTextChanged(text);

        Assert.Equal(1, draft.Count);
        Assert.Equal(0, Assert.Single(draft.Resolve(text)).Offset);
    }
}
