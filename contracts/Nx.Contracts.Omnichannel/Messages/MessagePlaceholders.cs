// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// The whole body of a customer message that has neither text nor a stored file: a word that names what is missing.
/// The connectors and the server store only these words, and the client shows a sentence for each. The words are stored in
/// message rows, so the value of one never changes.
/// </summary>
public static class MessagePlaceholders
{
    /// <summary>A picture that could not be fetched.</summary>
    public const string Picture = "[chat.photo]";

    /// <summary>A moving picture, as rows stored earlier have it; a connector stores <see cref="Picture"/> for one now.</summary>
    public const string StoredAnimatedPicture = "[chat.gif]";

    /// <summary>A video that could not be fetched.</summary>
    public const string Video = "[chat.video.msg]";

    /// <summary>A voice message that could not be fetched.</summary>
    public const string Voice = "[chat.voice]";

    /// <summary>A file that could not be fetched.</summary>
    public const string File = "[share.file]";

    /// <summary>A sticker without a picture.</summary>
    public const string Sticker = "[sticker]";

    /// <summary>A shared link without a title or an address.</summary>
    public const string Link = "[link]";

    /// <summary>A call that nobody answered.</summary>
    public const string MissedCall = "[call.missed]";

    /// <summary>A call that was answered.</summary>
    public const string AnsweredCall = "[call.answered]";

    /// <summary>Anything that cannot be shown.</summary>
    public const string Unsupported = "[unsupported]";

    /// <summary>A friend request without a greeting.</summary>
    public const string FriendRequest = "[friend.request]";
}
