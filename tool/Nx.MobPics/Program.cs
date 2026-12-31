using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using static H;

H.Out = args[0]; H.Only = args.Length > 1 ? args[1] : "";
Directory.CreateDirectory(H.Out);
PhoneFileHandoffHost.Handoff = new Handoff();
AppBuilder.Configure<ShellApplication>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    // A phone falls back to its colour emoji font; this machine has black and white ones that would win.
    .With(new FontManagerOptions { FontFallbacks = [new FontFallback { FontFamily = new FontFamily("Noto Color Emoji"), UnicodeRange = UnicodeRange.Parse("U+1F000-1FAFF,U+2600-27BF,U+FE0F,U+200D") }] })
    .SetupWithLifetime(H.Life);
Nx.UI.Components.Behaviors.DialogBehavior.KeepsSoftKeyboardClosed = true;
W.Show();
Size(390, 844);
AppShellViewModel shell = (AppShellViewModel)Root.DataContext!;
Pump(1500);
Scenes.Run(shell);

sealed class Handoff : IPhoneFileHandoff
{
    public string CopiesDirectory => Path.GetTempPath();
    public Task<bool> OpenAsync(string copyPath, CancellationToken ct) => Task.FromResult(true);
    public Task<bool> TrySaveToDownloadsAsync(string fileName, byte[] data, CancellationToken ct) => Task.FromResult(true);
}
