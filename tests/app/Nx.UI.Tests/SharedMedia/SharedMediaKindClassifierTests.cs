// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Text;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

public sealed class SharedMediaKindClassifierTests
{
    [Theory]
    [InlineData("video/mp4", "a.bin", false, SharedMediaKind.Video)]
    [InlineData("VIDEO/WEBM; codecs=vp9", "x", false, SharedMediaKind.Video)]
    [InlineData("", "clip.MOV", false, SharedMediaKind.Video)]
    [InlineData(null, "clip.mkv", false, SharedMediaKind.Video)]
    [InlineData("video/mp4", "a.png", true, SharedMediaKind.Video)]
    [InlineData("image/png", "a.bin", false, SharedMediaKind.Image)]
    [InlineData("", "a.bin", true, SharedMediaKind.Image)]
    [InlineData("application/pdf", "a.docx", false, SharedMediaKind.Pdf)]
    [InlineData("application/octet-stream", "Báo cáo.PDF", false, SharedMediaKind.Pdf)]
    [InlineData("", "a.doc", false, SharedMediaKind.Word)]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "x", false, SharedMediaKind.Word)]
    [InlineData("application/msword", "x", false, SharedMediaKind.Word)]
    [InlineData("", "a.pptx", false, SharedMediaKind.PowerPoint)]
    [InlineData("application/vnd.ms-powerpoint", "x", false, SharedMediaKind.PowerPoint)]
    [InlineData("application/vnd.openxmlformats-officedocument.presentationml.presentation", "x", false, SharedMediaKind.PowerPoint)]
    [InlineData("", "a.ppsx", false, SharedMediaKind.PowerPoint)]
    [InlineData("", "a.xlsx", false, SharedMediaKind.Excel)]
    [InlineData("application/vnd.ms-excel", "x", false, SharedMediaKind.Excel)]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "x", false, SharedMediaKind.Excel)]
    [InlineData("", "data.csv", false, SharedMediaKind.Excel)]
    [InlineData("", "a.avi", false, SharedMediaKind.Other)]
    [InlineData("application/zip", "a.zip", false, SharedMediaKind.Other)]
    [InlineData("", "notes.txt", false, SharedMediaKind.Other)]
    [InlineData("", "noext", false, SharedMediaKind.Other)]
    [InlineData(null, null, false, SharedMediaKind.Other)]
    [InlineData("  application/PDF  ", "", false, SharedMediaKind.Pdf)]
    public void Classify_DecisionTable(string? contentType, string? fileName, bool isImageHint, SharedMediaKind expected)
        => Assert.Equal(expected, SharedMediaKindClassifier.Classify(contentType, fileName, isImageHint));
}
