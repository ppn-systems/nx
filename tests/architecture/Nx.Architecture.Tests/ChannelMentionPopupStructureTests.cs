// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the channel @mention popup wiring: IME-safe key routing, focus-keeping rows, view-model-owned text.</summary>
public sealed partial class ChannelMentionPopupStructureTests
{
    private const string BehaviorPath = "ui/Nx.UI.Components/Behaviors/ComposerKeyboardBehavior.cs";
    private const string AxamlPath = "ui/Nx.UI.Components/Views/ConversationTimelineView.axaml";
    private const string CodeBehindPath = "ui/Nx.UI.Components/Views/ConversationTimelineView.axaml.cs";

    [Fact]
    public void ComposerKeyboardBehavior_RoutingMethodNeverHandlesBackspaceAndChecksComposition()
    {
        string body = BodyOf(Read(BehaviorPath), "public static bool TryRouteMentionPickerKey(");

        string first = body.TrimStart();
        Assert.StartsWith("if (", first, StringComparison.Ordinal);
        string firstStatement = first[..first.IndexOf('}', StringComparison.Ordinal)];
        Assert.Contains("Key.Back", firstStatement, StringComparison.Ordinal);
        Assert.Contains("return false;", firstStatement, StringComparison.Ordinal);
        Assert.Contains("IsComposing(", body, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(body, Regex.Escape("Key.Back")));
    }

    [Fact]
    public void TimelineViewBindsThePickerAndKeepsFocusInTheComposer()
    {
        string axaml = Read(AxamlPath);

        Assert.Contains("x:Name=\"ChannelMentionPopup\"", axaml, StringComparison.Ordinal);
        Assert.Contains("ChannelMentionPicker", axaml, StringComparison.Ordinal);
        Assert.Matches(FocusableFalse(), axaml);

        int start = axaml.IndexOf("<!-- Channel group @mention picker -->", StringComparison.Ordinal);
        int end = axaml.IndexOf("<!-- Suggested Link from Clipboard -->", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The picker block markers must stay in place.");
        string block = axaml[start..end];
        Assert.DoesNotContain("@all", block, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ChannelKind", block, StringComparison.Ordinal);
        Assert.DoesNotMatch(PlatformName(), block);
    }

    [Fact]
    public void CodeBehindPushesCaretAndComposition_AndNeverWritesComposerText()
    {
        string code = Read(CodeBehindPath);

        Assert.Contains("NotifyComposerCaretMoved(", code, StringComparison.Ordinal);
        Assert.Contains("ChannelMentionPicker.IsComposing =", code, StringComparison.Ordinal);
        Assert.Contains("TryRouteMentionPickerKey(", code, StringComparison.Ordinal);

        foreach (string member in new[] { "private void PushCaret(", "private void SyncComposing(", "private void OnChannelMentionTapped(", "private void AfterMentionAccepted(" })
        {
            string body = BodyOf(code, member);
            Assert.DoesNotContain("ComposerText =", body, StringComparison.Ordinal);
            Assert.DoesNotContain(".Text =", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PickerIsNotReimplementedInTheView()
    {
        string code = Read(CodeBehindPath);

        foreach (string forbidden in new[] { "ComposerMentionDraft", "TryPick", "ProviderUserId", "ChannelMentionWire" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        }
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string BodyOf(string text, string signature)
    {
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature + " not found.");
        int open = text.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return text[(open + 1)..i];
                }
            }
        }

        throw new InvalidOperationException("Unbalanced braces after " + signature);
    }

    [GeneratedRegex("Focusable\"\\s+Value=\"False\"")]
    private static partial Regex FocusableFalse();

    [GeneratedRegex("Zalo|Facebook|Messenger|Telegram", RegexOptions.IgnoreCase)]
    private static partial Regex PlatformName();
}
