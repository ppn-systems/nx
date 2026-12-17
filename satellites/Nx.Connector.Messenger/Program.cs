// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Connector.Messenger;

/// <summary>
/// Entry point for the Nx Facebook Page Messenger connector satellite.
/// Consumes outbound messages from PostgreSQL outbox and calls the Meta Graph API.
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Messenger connector satellite.
    /// </summary>
    public static void Main() => Console.WriteLine("Nx.Connector.Messenger skeleton ready.");
}
