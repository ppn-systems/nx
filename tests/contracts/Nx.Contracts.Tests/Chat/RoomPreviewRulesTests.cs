// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Xunit;

namespace Nx.Contracts.Tests.Chat;

/// <summary>A room preview is cut between characters as a reader sees them, never inside one.</summary>
public sealed class RoomPreviewRulesTests
{
    [Theory]
    [InlineData("e\u0323\u0302")] // Vietnamese "ệ" as typed in decomposed form: a letter and two combining marks.
    [InlineData("\U0001F600")] // A surrogate pair.
    [InlineData("\U0001F468\u200D\U0001F469\u200D\U0001F467")] // A family joined into one emoji.
    [InlineData("\U0001F1FB\U0001F1F3")] // A flag of two regional indicators.
    public void Cut_CharacterAcrossTheLimit_IsLeftOutWhole(string character)
    {
        ArgumentNullException.ThrowIfNull(character);

        for (int inside = 1; inside < character.Length; inside++)
        {
            string head = new('a', RoomPreviewRules.MaxPreviewLength - inside);

            Assert.Equal(head, RoomPreviewRules.Cut(head + character + "tail"));
        }
    }

    [Fact]
    public void Cut_CharacterEndingAtTheLimit_IsKept()
    {
        string text = new string('a', RoomPreviewRules.MaxPreviewLength - 3) + "e\u0323\u0302";

        Assert.Equal(text, RoomPreviewRules.Cut(text + "b"));
        Assert.Equal(text, RoomPreviewRules.Cut(text));
    }

    [Fact]
    public void Cut_WorstCaseText_IsAtMostThreeUtf8BytesPerUnit()
        => Assert.Equal(3 * RoomPreviewRules.MaxPreviewLength, Encoding.UTF8.GetByteCount(RoomPreviewRules.Cut(new string('ệ', 500))));

    [Theory]
    [InlineData("image/png", "a.png", LastMessageAttachmentKind.Image)]
    [InlineData("video/mp4", "a.bin", LastMessageAttachmentKind.Video)]
    [InlineData("application/octet-stream", "a.MOV", LastMessageAttachmentKind.Video)]
    [InlineData("application/pdf", "a.pdf", LastMessageAttachmentKind.File)]
    public void KindOfAttachment_FollowsContentTypeThenExtension(string contentType, string fileName, LastMessageAttachmentKind expected)
        => Assert.Equal(expected, RoomPreviewRules.KindOfAttachment(contentType, fileName));

    [Theory]
    [InlineData("a.png", "a.png", true)]
    [InlineData("Đã gửi ảnh (a.png)", "a.png", true)]
    [InlineData("Sent a file (hop-dong.pdf)", "hop-dong.pdf", true)]
    [InlineData("Xem a.png giúp mình", "a.png", false)]
    [InlineData("", "a.png", false)]
    [InlineData(null, "a.png", false)]
    [InlineData("()", "", false)]
    public void IsGeneratedAttachmentText_IsTheFileNameOrEndsWithItInParentheses(string? body, string fileName, bool expected)
        => Assert.Equal(expected, RoomPreviewRules.IsGeneratedAttachmentText(body, fileName));

    [Theory]
    [InlineData("image/png", RemovedFileKind.Picture)]
    [InlineData("IMAGE/JPEG", RemovedFileKind.Picture)]
    [InlineData("video/mp4", RemovedFileKind.File)]
    [InlineData("audio/ogg", RemovedFileKind.File)]
    [InlineData("application/pdf", RemovedFileKind.File)]
    [InlineData(null, RemovedFileKind.File)]
    public void KindOfRemoved_TellsAPictureFromEveryOtherFile(string? contentType, RemovedFileKind expected)
        => Assert.Equal(expected, RoomPreviewRules.KindOfRemoved(contentType));
}
