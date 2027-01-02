// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Media.Tests;

public sealed class OutboundAttachmentLoaderTests
{
    // No real row gives two image types different limits, so the platform here is made up.
    [Fact]
    public async Task AnImageUnderAnotherImageType_IsHeldToTheLimitOfWhatItIs_ByItsRealLength()
    {
        ChannelCapabilities platform = new()
        {
            Kind = ChannelKind.FacebookPage,
            Linking = AccountLinking.None,
            Attachments = [new("image/jpeg", 1000, false), new("image/png", MediaBytes.Png.Length - 1, false)],
        };
        FakeBlobStore blobs = new();
        blobs.Objects["obj"] = (MediaBytes.Png, "image/jpeg");
        OutboundAttachmentLoader loader = new(null, blobs, platform, asciiFileNames: false);

        (LoadedOutboundAttachment? file, OutboundFileFailure? failure) = await loader
            .FetchAsync(new ResolvedOutboundAttachment(new OutboundAttachment("obj", "a.jpg", "image/jpeg", 1), platform.Attachments[0]), default)
            .ConfigureAwait(true);

        Assert.Null(file);
        Assert.Equal(new OutboundFileFailure("attachment_too_large", false), failure);
    }
}
