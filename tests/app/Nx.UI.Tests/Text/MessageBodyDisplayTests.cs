// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Text;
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
    };

    public static TheoryData<string?> NearMisses => new()
    {
        " [call.missed]",
        "[call.missed] ",
        "[CALL.MISSED]",
        "hi [call.missed]",
        "[sticker]",
        "[link]",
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
    [InlineData("CallMissed", MessageBodyDisplay.CallMissedToken)]
    [InlineData("CallAnswered", MessageBodyDisplay.CallAnsweredToken)]
    [InlineData("Unsupported", MessageBodyDisplay.UnsupportedToken)]
    public void TokenConstants_MatchTheConnectorClassifier(string name, string token)
    {
        string path = Path.Combine(FindRepositoryRoot(), "satellites", "Nx.Connector.Zalo", "Inbound", "ZaloContentClassifier.cs");
        string text = File.ReadAllText(path);
        Assert.Contains($"public const string {name} = \"{token}\";", text, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(dir.FullName, "satellites")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
