// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Channels;

/// <summary>An ordered set of reactions a platform offers, with the glyph mapping used by chips and the picker; reference equality is the palette identity.</summary>
public sealed class ReactionPalette
{
    private readonly ZaloReactionChoice[] _choices;

    /// <summary>Initializes a palette from <paramref name="choices"/> (copied).</summary>
    /// <param name="choices">The choices in display order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="choices"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="choices"/> is empty.</exception>
    public ReactionPalette(IReadOnlyList<ZaloReactionChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Count == 0)
        {
            throw new ArgumentException("A palette needs at least one choice.", nameof(choices));
        }

        this._choices = new ZaloReactionChoice[choices.Count];
        for (int i = 0; i < this._choices.Length; i++)
        {
            this._choices[i] = choices[i];
        }
    }

    /// <summary>Gets the choices in display order.</summary>
    public IReadOnlyList<ZaloReactionChoice> Choices => this._choices;

    /// <summary>Returns the glyph of <paramref name="reaction"/>, or an empty string for <see cref="Reaction.None"/> and undefined values.</summary>
    /// <param name="reaction">The reaction kind.</param>
    /// <returns>The glyph or an empty string.</returns>
    public string EmojiOf(Reaction reaction)
    {
        for (int i = 0; i < this._choices.Length; i++)
        {
            if (this._choices[i].Reaction == reaction)
            {
                return this._choices[i].Emoji;
            }
        }

        return string.Empty;
    }

    /// <summary>Resolves a glyph (ordinal compare) back to its reaction kind.</summary>
    /// <param name="emoji">The glyph.</param>
    /// <param name="reaction">The reaction kind, or <see cref="Reaction.None"/>.</param>
    /// <returns><see langword="true"/> when the palette contains the glyph.</returns>
    public bool TryFromEmoji(string? emoji, out Reaction reaction)
    {
        for (int i = 0; i < this._choices.Length; i++)
        {
            if (string.Equals(this._choices[i].Emoji, emoji, StringComparison.Ordinal))
            {
                reaction = this._choices[i].Reaction;
                return true;
            }
        }

        reaction = Reaction.None;
        return false;
    }
}
