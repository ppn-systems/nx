// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Xunit;

namespace Nx.Contracts.Tests.Omnichannel;

public sealed class QrLoginUpdatedEventTests
{
    // The field was a bool, "the proxy could not be used": a server or a portal of that release writes and reads 0 and 1.
    [Theory]
    [InlineData(0, QrLoginFailure.None)]
    [InlineData(1, QrLoginFailure.ProxyUnavailable)]
    public void TheLastByte_OfTheOldBool_ReadsAsBefore(byte old, QrLoginFailure failure)
    {
        using QrLoginUpdatedEvent written = new() { LoginId = Guid.CreateVersion7(), Failure = QrLoginFailure.Interrupted };
        byte[] bytes = written.Serialize();
        Assert.Equal((byte)QrLoginFailure.Interrupted, bytes[^1]);
        bytes[^1] = old;

        using QrLoginUpdatedEvent read = QrLoginUpdatedEvent.Deserialize(bytes);

        Assert.Equal(failure, read.Failure);
        Assert.Equal(written.LoginId, read.LoginId);
    }
}
