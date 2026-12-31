// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Connector.Messenger.Media;
using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Media;

public sealed class MessengerMediaTypesTests
{
    [Theory]
    [InlineData("image", "Image")]
    [InlineData("video", "Video")]
    [InlineData("audio", "Audio")]
    [InlineData("file", "Any")]
    public void TryGetFamily_MapsTheDownloadedTypes(string type, string family)
    {
        Assert.True(MessengerMediaTypes.TryGetFamily(type, out MediaFamily actual));
        Assert.Equal(family, actual.ToString());
    }

    [Theory]
    [InlineData("location")]
    [InlineData("template")]
    [InlineData("fallback")]
    [InlineData("")]
    [InlineData("IMAGE")]
    [InlineData("files")]
    public void TryGetFamily_UnknownType_IsNotDownloaded(string type)
        => Assert.False(MessengerMediaTypes.TryGetFamily(type, out _));
}
