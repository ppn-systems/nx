// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Text;
using Xunit;

namespace Nx.UI.Tests.Text;

public sealed class FileBadgeClassifierTests
{
    [Theory]
    [InlineData("note.mp3")]
    [InlineData("note.m4a")]
    [InlineData("note.aac")]
    [InlineData("note.ogg")]
    [InlineData("note.wav")]
    public void Classify_AudioExtensions_AreAudBadge(string fileName)
        => Assert.Equal((4, "AUD"), FileBadgeClassifier.Classify(fileName));

    [Fact]
    public void Classify_Pdf_StaysPdfBadge()
        => Assert.Equal((0, "PDF"), FileBadgeClassifier.Classify("a.pdf"));

    [Fact]
    public void Classify_Mp4_StaysVidBadge()
        => Assert.Equal((4, "VID"), FileBadgeClassifier.Classify("clip.mp4"));
}
