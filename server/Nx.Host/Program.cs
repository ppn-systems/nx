using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Nx.Host.Configuration;

namespace Nx.Host;

/// <summary>
/// Entry point for the Nx Nalix realtime server host.
/// </summary>
public static partial class Program
{
    /// <summary>
    /// Starts the Nx realtime WebSocket server host.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static async Task Main(string[] args)
    {
        _ = args;

        using ILoggerFactory loggerFactory = LoggerFactory.Create(static b =>
            _ = b.SetMinimumLevel(LogLevel.Information).AddConsole());

        ILogger logger = loggerFactory.CreateLogger("Nx.Host");
        NxHostOptions options = NxHostOptions.FromEnvironment();

        NetworkApplication app = Startup.Build(options, logger);
        try
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                string publicKeyHex = Startup.GetServerPublicKeyHex();
                LogStarting(logger, options.WebSocketHost, options.WebSocketPort, options.WebSocketPath, publicKeyHex);
            }

            using CancellationTokenSource cts = new();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            await app.RunAsync(cts.Token).ConfigureAwait(false);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Nx.Host listening on ws://{Host}:{Port}{Path} (ServerPublicKeyHex={PublicKeyHex})")]
    private static partial void LogStarting(ILogger logger, string host, ushort port, string path, string publicKeyHex);
}
