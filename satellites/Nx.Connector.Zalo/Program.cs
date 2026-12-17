using System;

namespace Nx.Connector.Zalo;

/// <summary>
/// Entry point for the Nx Zalo personal-account connector satellite.
/// Communicates with Nx.Host via PostgreSQL inbox/outbox tables and LISTEN/NOTIFY.
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Zalo connector satellite.
    /// </summary>
    public static void Main() => Console.WriteLine("Nx.Connector.Zalo skeleton ready.");
}
