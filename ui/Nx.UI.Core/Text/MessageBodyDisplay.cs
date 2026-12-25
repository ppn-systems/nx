// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;

namespace Nx.UI.Core.Text;

/// <summary>
/// Maps the placeholder bodies a channel connector stores for calls and unrenderable provider
/// messages to localized display text. Pure: no state, no I/O. Display paths call this; the raw
/// <c>ChatMessageItem.Body</c> stays raw for copy, forward, edit and search.
/// </summary>
/// <remarks>
/// Maps only in external-channel rooms (<c>externalChannel is not null</c>). In internal chat no
/// connector writes these tokens, so a member who types exactly <c>[call.missed]</c> keeps seeing
/// what they typed. In an external room a customer who types exactly <c>[unsupported]</c> is
/// indistinguishable from the connector placeholder (the whole body is the signal); that residual
/// collision is accepted, which is why only whole-body exact matches map.
/// </remarks>
public static class MessageBodyDisplay
{
    /// <summary>Mirror of the connector constant in <c>satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs</c>.</summary>
    public const string CallMissedToken = "[call.missed]";

    /// <summary>Mirror of the connector constant in <c>satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs</c>.</summary>
    public const string CallAnsweredToken = "[call.answered]";

    /// <summary>Mirror of the connector constant in <c>satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs</c>.</summary>
    public const string UnsupportedToken = "[unsupported]";

    /// <summary>A picture the connector could not fetch: it stores the provider's message type in brackets.</summary>
    public const string PhotoNotFetchedToken = "[chat.photo]";

    /// <summary>As <see cref="PhotoNotFetchedToken"/>, for an animated picture.</summary>
    public const string GifNotFetchedToken = "[chat.gif]";

    /// <summary>As <see cref="PhotoNotFetchedToken"/>, for a video.</summary>
    public const string VideoNotFetchedToken = "[chat.video.msg]";

    /// <summary>As <see cref="PhotoNotFetchedToken"/>, for a file.</summary>
    public const string FileNotFetchedToken = "[share.file]";

    /// <summary>As <see cref="PhotoNotFetchedToken"/>, for a voice message.</summary>
    public const string VoiceNotFetchedToken = "[chat.voice]";

    /// <summary>True only for an exact, whole-body token match inside an external-channel room.</summary>
    public static bool IsPlaceholder(string? body, ChannelKind? externalChannel)
        => externalChannel is not null && KeyOf(body) is not null;

    /// <summary>Returns the localized text for a placeholder body, otherwise the body unchanged.</summary>
    public static string Resolve(string? body, ChannelKind? externalChannel, LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        if (externalChannel is not null && KeyOf(body) is string key)
        {
            return localization.Get(key);
        }

        return body ?? string.Empty;
    }

    private static string? KeyOf(string? body)
    {
        if (string.Equals(body, CallMissedToken, StringComparison.Ordinal))
        {
            return "ChannelBodyCallMissed";
        }

        if (string.Equals(body, CallAnsweredToken, StringComparison.Ordinal))
        {
            return "ChannelBodyCallAnswered";
        }

        return body switch
        {
            UnsupportedToken => "ChannelBodyUnsupported",
            PhotoNotFetchedToken or GifNotFetchedToken => "ChannelBodyImageNotFetched",
            VideoNotFetchedToken => "ChannelBodyVideoNotFetched",
            FileNotFetchedToken => "ChannelBodyFileNotFetched",
            VoiceNotFetchedToken => "ChannelBodyVoiceNotFetched",
            _ => null,
        };
    }
}
