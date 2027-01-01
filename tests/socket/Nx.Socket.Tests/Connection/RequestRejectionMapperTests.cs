// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Socket.Tests.Connection;

public sealed class RequestRejectionMapperTests
{
    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, OpStatus.RateLimited)]
    [InlineData(ProtocolReason.SERVICE_UNAVAILABLE, OpStatus.Unavailable)]
    [InlineData(ProtocolReason.FORBIDDEN, OpStatus.Forbidden)]
    [InlineData(ProtocolReason.UNAUTHENTICATED, OpStatus.Unauthorized)]
    [InlineData(ProtocolReason.MALFORMED_PACKET, OpStatus.Fault)]
    public void TryMap_Rejection_ReturnsMappedStatus(ProtocolReason reason, OpStatus expected)
    {
        RequestRejectedException ex = new(reason, ProtocolAdvice.RETRY, 0x2010, 7, TimeSpan.FromSeconds(1), 3);

        Assert.True(RequestRejectionMapper.TryMap(ex, out OpStatus status));
        Assert.Equal(expected, status);
    }

    [Fact]
    public void TryMap_OtherException_ReturnsFalse()
    {
        Assert.False(RequestRejectionMapper.TryMap(new InvalidOperationException("x"), out OpStatus status));
        Assert.Equal(OpStatus.Fault, status);
    }
}
