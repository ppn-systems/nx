using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Nx.Sidecar;

/// <summary>
/// Entry point for the Nx slim HTTP sidecar (FB Messenger webhook, file presign, and server discovery).
/// </summary>
public static class Program
{
    /// <summary>
    /// Starts the Nx HTTP sidecar.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
        WebApplication app = builder.Build();

        _ = app.MapGet("/healthz", () => Results.Ok("ok"));

        app.Run();
    }
}
