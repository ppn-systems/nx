// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Net;
using System.Net.Sockets;

namespace Nx.Satellites.Media.Tests;

/// <summary>A real <see cref="S3MediaBlobStore"/> pointed at a loopback port that does not answer.</summary>
internal static class S3FailureServer
{
    public static S3MediaBlobStore Store(int port)
        => new(new S3BlobStoreSettings("bucket", "access", "secretsecretsecret", $"http://127.0.0.1:{port}", ForcePathStyle: true));

    /// <summary>A port that was free a moment ago and has no listener.</summary>
    public static int ClosedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
