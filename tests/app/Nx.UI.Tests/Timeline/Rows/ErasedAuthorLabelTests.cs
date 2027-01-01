// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

public sealed class ErasedAuthorLabelTests
{
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Người dùng đã xoá")]
    [InlineData(AppLocale.English, "Deleted user")]
    public void MapMessage_SenderErased_UsesLocalizedLabel_InViAndEn(AppLocale locale, string expected)
    {
        LocalizationService loc = new() { Locale = locale };

        ChatMessageItem item = WorkspaceModelMapper.MapMessage(Snapshot(s_other, erased: true), s_me, "Me", loc);

        Assert.Equal(expected, item.SenderName);
    }

    [Fact]
    public void MapMessage_NotErased_UsesUnchangedFallback()
    {
        LocalizationService loc = new();

        ChatMessageItem item = WorkspaceModelMapper.MapMessage(Snapshot(s_other, erased: false), s_me, "Me", loc);

        Assert.Equal(loc.Format("FallbackColleagueNameFormat", s_other.ToString("N")[..4]), item.SenderName);
    }

    [Fact]
    public void MapMessage_OwnMessage_NeverUsesErasedLabel()
    {
        LocalizationService loc = new();

        ChatMessageItem item = WorkspaceModelMapper.MapMessage(Snapshot(s_me, erased: true), s_me, "Me", loc);

        Assert.Equal("Me", item.SenderName);
    }

    private static ChatMessageSnapshot Snapshot(Guid sender, bool erased)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            1,
            sender,
            Guid.Empty,
            MessageKind.User,
            Guid.Empty,
            "hello",
            [],
            false,
            0,
            0,
            false,
            SenderErased: erased);
}
