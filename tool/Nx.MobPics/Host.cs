using Avalonia.Layout;
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views;

/// Phone lifetime: the shell takes its single-view path, as on Android and iOS; the view goes into a headless window.
sealed class PhoneLifetime : ISingleViewApplicationLifetime
{
    public Window Window = null!;
    static Window Make() => new() { Width = 390, Height = 844, WindowDecorations = WindowDecorations.None };
    public Grid Bars = null!;
    Control? _main;
    public Control? MainView
    {
        get => _main;
        set { _main = value; Window = Make(); Bars = new() { IsHitTestVisible = false, ZIndex = 999 }; Window.Content = new Panel { Children = { value!, Bars } }; }
    }
}

static class H
{
    public static PhoneLifetime Life = new();
    public static Window W => Life.Window;
    public static AppShellView Root => (AppShellView)Life.MainView!;
    public static string Out = "";
    public static string Only = "";

    public static void Pump(int ms = 350)
    {
        Stopwatch s = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Thread.Sleep(5);
        }
        while (s.ElapsedMilliseconds < ms);
        Dispatcher.UIThread.RunJobs();
    }

    // The margins a phone reports: iPhone 14 (47/34) and an Android phone with gesture navigation (24/16).
    public static void Size(int w, int h)
    {
        W.Width = w; W.Height = h;
        bool phone = w < 700;
        bool ios = h > 800;
        Root.Padding = !phone ? default : ios ? new Thickness(0, 47, 0, 34) : new Thickness(0, 24, 0, 16);
        Life.Bars.Children.Clear();
        if (phone)
        {
            TextBlock Bar(string t, HorizontalAlignment a) => new()
            {
                Text = t, FontSize = ios ? 15 : 12, FontWeight = FontWeight.SemiBold, HorizontalAlignment = a,
                VerticalAlignment = VerticalAlignment.Top, Margin = ios ? new Thickness(32, 15, 32, 0) : new Thickness(16, 4, 16, 0),
                FontFamily = Root.FontFamily,
                [!TextBlock.ForegroundProperty] = Root[!Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty],
            };
            Life.Bars.Children.Add(Bar("9:41", HorizontalAlignment.Left));
            Life.Bars.Children.Add(Bar("5G  100%", HorizontalAlignment.Right));
            Border home = new() { Width = ios ? 134 : 108, Height = ios ? 5 : 3, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, ios ? 8 : 6), Opacity = 0.85 };
            home[!Border.BackgroundProperty] = Root[!TemplatedControl.ForegroundProperty];
            Life.Bars.Children.Add(home);
        }

        W.SetRenderScaling(2);
        Pump(300);
    }

    public static void Shot(string name)
    {
        if (Only.Length > 0 && !name.Contains(Only)) { return; }
        Pump(450);
        using WriteableBitmap? f = W.CaptureRenderedFrame();
        f!.Save(Path.Combine(Out, name + ".png"), new PngBitmapEncoderOptions());
        Console.WriteLine($"{name} {f.PixelSize}");
    }

    public static IEnumerable<T> All<T>() where T : Visual => W.GetVisualDescendants().OfType<T>();
    public static T Named<T>(string name) where T : Control => All<T>().First(c => c.Name == name && c.IsEffectivelyVisible);

    public static Point Mid(Visual v) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), W)!.Value;

    // A phone draws its popups inside the window; the headless platform would give each its own.
    public static void OverlayPopups()
    {
        foreach (Control c in All<Control>())
        {
            object? fly = c is Button b ? b.Flyout : null;
            foreach (object? f in new[] { fly, c.ContextFlyout })
            {
                if (f is PopupFlyoutBase)
                {
                    object? p = typeof(PopupFlyoutBase).GetProperty("Popup", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(f);
                    ((Popup)p!).ShouldUseOverlayLayer = true;
                }
            }
        }
    }

    public static void Tap(Visual v) => TapAt(Mid(v));
    public static void TapAt(Point p)
    {
        IHeadlessTouchPointer t = W.TouchBegin(p, RawInputModifiers.None);
        Pump(40);
        W.TouchEnd(t, p, RawInputModifiers.None);
        Pump(300);
    }

    public static void Hold(Visual v, Point? at = null)
    {
        Point p = at ?? Mid(v);
        IHeadlessTouchPointer t = W.TouchBegin(p, RawInputModifiers.None);
        Pump(900);
        Console.WriteLine($"  during hold: open popups {All<OverlayPopupHost>().Count()} hit {(W.InputHitTest(p) as Visual)?.GetType().Name}");
        W.TouchEnd(t, p, RawInputModifiers.None);
        Pump(300);
    }
    public static void Esc() { W.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump(250); }
}
