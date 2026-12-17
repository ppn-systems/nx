using Android.App;
using Android.Content.PM;
using Avalonia;
using Avalonia.Android;
using Nx.Shell;

namespace Nx.Android;

/// <summary>
/// Main Android activity hosting the Nx Avalonia application.
/// </summary>
[Activity(
    Label = "Nx",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity<NxApplication>
{
    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder)
            .WithInterFont();
}
