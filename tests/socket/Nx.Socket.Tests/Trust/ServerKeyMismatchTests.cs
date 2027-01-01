// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.WebSockets;
using Nalix.Abstractions.Exceptions;
using Nx.Socket.Trust;
using Xunit;

namespace Nx.Socket.Tests.Trust;

public sealed class ServerKeyMismatchTests
{
    [Fact]
    public void AFailedProofOfTheServersIdentity_IsAMismatch()
        => Assert.True(ServerKeyMismatch.IsMatch(new ServerIdentityException("any wording")));

    [Fact]
    public void AnyOtherFailure_WhateverItsText_IsNotAMismatch()
    {
        Exception[] connectionProblems =
        [
            new NetworkException("SessionChallenge proof is invalid. Possible Man-in-the-Middle attack."),
            new NetworkException("The connection was closed."),
            new TimeoutException("SessionChallenge proof is invalid."),
            new IOException("The connection was dropped."),
            new WebSocketException("proof is invalid"),
        ];

        Assert.All(connectionProblems, static failure => Assert.False(ServerKeyMismatch.IsMatch(failure), failure.ToString()));
    }
}
