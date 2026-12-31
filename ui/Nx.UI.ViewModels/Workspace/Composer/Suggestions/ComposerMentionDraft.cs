// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// Tracks the @mention spans picked into the composer text of an omnichannel group conversation. Spans follow the text
/// through edits and are re-verified against the final body at send time. Provider ids and names live in memory only
/// and are never persisted with drafts.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class ComposerMentionDraft
{
    private readonly List<Span> _spans = [];
    private string _snapshot = string.Empty;

    /// <summary>Number of tracked spans.</summary>
    public int Count => _spans.Count;

    /// <summary>Returns <see langword="true"/> when <paramref name="index"/> lies inside a tracked span.</summary>
    public bool Covers(int index)
    {
        foreach (Span span in _spans)
        {
            if (index >= span.Offset && index < span.Offset + span.Token.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Forgets every span and the text snapshot.</summary>
    public void Clear()
    {
        _spans.Clear();
        _snapshot = string.Empty;
    }

    /// <summary>Forgets every span and takes <paramref name="text"/> as the current text (after a draft restore).</summary>
    public void Reset(string text)
    {
        _spans.Clear();
        _snapshot = text ?? string.Empty;
    }

    /// <summary>
    /// Replaces <c>[atIndex, caret)</c> by <c>@Name </c> and records the span. Returns <see langword="false"/> with the
    /// state unchanged when the pick is not acceptable.
    /// </summary>
    public bool TryPick(
        string currentText,
        int atIndex,
        int caret,
        string providerUserId,
        string displayName,
        out string newText,
        out int newCaret)
    {
        newText = currentText ?? string.Empty;
        newCaret = caret;
        if (string.IsNullOrWhiteSpace(providerUserId)
            || string.IsNullOrWhiteSpace(displayName)
            || providerUserId.Length > ChannelMentionWire.MaxProviderUserIdLength
            || _spans.Count >= ComposerLimits.MaxChannelMentions
            || atIndex < 0
            || atIndex >= newText.Length
            || caret <= atIndex
            || caret > newText.Length
            || newText[atIndex] != '@'
            || this.Covers(atIndex))
        {
            return false;
        }

        string token = "@" + displayName.Trim().Normalize(NormalizationForm.FormC);
        string inserted = token + " ";
        string result = string.Concat(newText.AsSpan(0, atIndex), inserted, newText.AsSpan(caret));
        this.ShiftSpans(atIndex, caret, inserted.Length);
        _spans.Add(new Span(providerUserId, token, atIndex));
        _snapshot = result;
        newText = result;
        newCaret = atIndex + inserted.Length;
        return true;
    }

    /// <summary>Applies a composer text change to the tracked spans: shifts the ones after the edit, drops the ones it touches.</summary>
    public void OnTextChanged(string newText)
    {
        newText ??= string.Empty;
        if (string.Equals(newText, _snapshot, StringComparison.Ordinal))
        {
            return;
        }

        string old = _snapshot;
        int max = Math.Min(old.Length, newText.Length);
        int prefix = 0;
        while (prefix < max && old[prefix] == newText[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        int suffixMax = max - prefix;
        while (suffix < suffixMax && old[old.Length - 1 - suffix] == newText[newText.Length - 1 - suffix])
        {
            suffix++;
        }

        int oldEnd = old.Length - suffix;
        int newLen = newText.Length - suffix - prefix;
        this.ShiftSpans(prefix, oldEnd, newLen);
        _snapshot = newText;
    }

    /// <summary>
    /// Builds the outbound mention list over <paramref name="finalBody"/> (the text actually sent). A span whose token
    /// is no longer present is dropped. Never throws; returns an empty list when nothing survives.
    /// </summary>
    public ChannelMentionWire[] Resolve(string finalBody)
    {
        finalBody ??= string.Empty;
        if (_spans.Count == 0)
        {
            return [];
        }

        List<Span> ordered = [.. _spans];
        ordered.Sort(static (a, b) => a.Offset.CompareTo(b.Offset));
        List<ChannelMentionWire> result = new(ordered.Count);
        bool unchanged = string.Equals(finalBody, _snapshot, StringComparison.Ordinal);
        int searchFrom = 0;
        foreach (Span span in ordered)
        {
            if (result.Count >= ComposerLimits.MaxChannelMentions)
            {
                break;
            }

            int offset = -1;
            if (unchanged)
            {
                if (span.Offset >= searchFrom
                    && span.Offset + span.Token.Length <= finalBody.Length
                    && finalBody.AsSpan(span.Offset, span.Token.Length).SequenceEqual(span.Token))
                {
                    offset = span.Offset;
                }
            }
            else
            {
                offset = FindToken(finalBody, span.Token, searchFrom);
            }

            if (offset < 0)
            {
                continue;
            }

            result.Add(new ChannelMentionWire { ProviderUserId = span.ProviderUserId, Offset = offset, Length = span.Token.Length });
            searchFrom = offset + span.Token.Length;
        }

        return [.. result];
    }

    private static int FindToken(string body, string token, int searchFrom)
    {
        int from = searchFrom;
        while (from <= body.Length - token.Length)
        {
            int index = body.IndexOf(token, from, StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }

            if (MentionSpanResolver.IsBoundaryBefore(body, index) && MentionSpanResolver.IsBoundaryAfter(body, index + token.Length))
            {
                return index;
            }

            from = index + 1;
        }

        return -1;
    }

    private void ShiftSpans(int start, int oldEnd, int newLen)
    {
        int delta = newLen - (oldEnd - start);
        for (int i = _spans.Count - 1; i >= 0; i--)
        {
            Span span = _spans[i];
            int end = span.Offset + span.Token.Length;
            if (end <= start)
            {
                continue;
            }

            if (span.Offset >= oldEnd)
            {
                _spans[i] = span with { Offset = span.Offset + delta };
                continue;
            }

            _spans.RemoveAt(i);
        }
    }

    private readonly record struct Span(string ProviderUserId, string Token, int Offset);
}
