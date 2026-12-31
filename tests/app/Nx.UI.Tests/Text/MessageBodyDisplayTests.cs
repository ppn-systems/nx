// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Text.MessageText;
using Xunit;

namespace Nx.UI.Tests.Text;

/// <summary>The pure placeholder-body mapper.</summary>
public sealed class MessageBodyDisplayTests
{
    public static TheoryData<string, string, string> Tokens => new()
    {
        { "[call.missed]", "Cuộc gọi nhỡ", "Missed call" },
        { "[call.answered]", "Cuộc gọi", "Call" },
        { "[unsupported]", "Tin nhắn chưa hỗ trợ — xem trên điện thoại", "Unsupported message — view it on your phone" },
        { "[sticker]", "Nhãn dán — xem trên điện thoại", "Sticker — view it on your phone" },
        { "[link]", "Liên kết — xem trên điện thoại", "Link — view it on your phone" },
    };

    /// <summary>Every word of the closed set, read from the class so that a new one cannot be left out.</summary>
    public static TheoryData<string> EveryPlaceholder =>
    [
        .. typeof(MessagePlaceholders).GetFields(BindingFlags.Public | BindingFlags.Static).Select(static f => (string)f.GetRawConstantValue()!),
    ];

    public static TheoryData<string?> NearMisses => new()
    {
        " [call.missed]",
        "[call.missed] ",
        "[CALL.MISSED]",
        "hi [call.missed]",
        "[message]",
        "[image]",
        string.Empty,
        null,
    };

    [Theory]
    [MemberData(nameof(Tokens))]
    public void Resolve_ExternalRoom_MapsEachToken_Vietnamese(string token, string vi, string en)
    {
        _ = en;
        LocalizationService loc = new() { Locale = AppLocale.Vietnamese };
        Assert.Equal(vi, MessageBodyDisplay.Resolve(token, ChannelKind.ZaloPersonal, loc));
    }

    [Theory]
    [MemberData(nameof(Tokens))]
    public void Resolve_ExternalRoom_MapsEachToken_English(string token, string vi, string en)
    {
        _ = vi;
        LocalizationService loc = new() { Locale = AppLocale.English };
        Assert.Equal(en, MessageBodyDisplay.Resolve(token, ChannelKind.ZaloPersonal, loc));
    }

    [Theory]
    [MemberData(nameof(Tokens))]
    public void Resolve_InternalRoom_ReturnsTypedTokenUnchanged(string token, string vi, string en)
    {
        _ = vi;
        _ = en;
        Assert.Equal(token, MessageBodyDisplay.Resolve(token, null, new LocalizationService()));
    }

    [Theory]
    [MemberData(nameof(NearMisses))]
    public void Resolve_NearMisses_AreUnchanged(string? body)
    {
        Assert.Equal(body ?? string.Empty, MessageBodyDisplay.Resolve(body, ChannelKind.ZaloPersonal, new LocalizationService()));
        Assert.False(MessageBodyDisplay.IsPlaceholder(body, ChannelKind.ZaloPersonal));
    }

    [Fact]
    public void IsPlaceholder_MatchesOnlyExactTokensInExternalRooms()
    {
        Assert.True(MessageBodyDisplay.IsPlaceholder("[call.missed]", ChannelKind.ZaloPersonal));
        Assert.True(MessageBodyDisplay.IsPlaceholder("[call.answered]", ChannelKind.FacebookPage));
        Assert.True(MessageBodyDisplay.IsPlaceholder("[unsupported]", ChannelKind.ZaloPersonal));
        Assert.False(MessageBodyDisplay.IsPlaceholder("[call.missed]", null));
        Assert.False(MessageBodyDisplay.IsPlaceholder("[call.missed]x", ChannelKind.ZaloPersonal));
    }

    [Theory]
    [MemberData(nameof(EveryPlaceholder))]
    public void EveryWordOfTheSet_HasASentenceInBothLanguages(string word)
    {
        foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
        {
            string shown = MessageBodyDisplay.Resolve(word, ChannelKind.ZaloPersonal, new LocalizationService { Locale = locale });

            Assert.NotEqual(word, shown);
            // A missing string shows its key.
            Assert.DoesNotContain("ChannelBody", shown, StringComparison.Ordinal);
        }
    }
}
