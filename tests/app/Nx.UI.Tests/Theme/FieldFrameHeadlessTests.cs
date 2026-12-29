// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>
/// A field without a frame of its own (<c>search inline</c>, <c>bare</c>) draws none in any state, and the frame drawn
/// around a search field takes the accent colour while the field has the focus. The views are those whose markup uses
/// these classes, so a new one is measured without being listed here.
/// </summary>
[Collection("Headless")]
public sealed class FieldFrameHeadlessTests
{
    private static readonly string[][] s_classes = [["search", "inline"], ["bare"]];

    public static TheoryData<string, string> Views()
    {
        TheoryData<string, string> data = [];
        foreach (string name in UsingViews().Keys)
        {
            data.Add(name, "Light");
            data.Add(name, "Dark");
        }

        return data;
    }

    [Fact]
    public void TheWalk_FindsBothKindsOfField()
    {
        Dictionary<string, int> views = UsingViews();

        Assert.Contains(typeof(ConversationListView).FullName!, views.Keys);
        Assert.Contains("Nx.UI.Components.Views.Composer.ComposerInputView", views.Keys);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public async Task AFieldWithoutItsOwnFrame_DrawsNoneAndDoesNotMove(string view, string theme)
    {
        int expected = UsingViews()[view];
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                Control control = (Control)Activator.CreateInstance(typeof(ConversationListView).Assembly.GetType(view, throwOnError: true)!)!;
                ThemeVariant variant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
                Window window = Show(control, variant);
                try
                {
                    List<TextBox> fields = Fields(control);
                    Assert.Equal(expected, fields.Count);
                    foreach (TextBox field in fields)
                    {
                        // A field in a flyout is measured where the flyout is not in the way.
                        if (TopLevel.GetTopLevel(field) is null)
                        {
                            Window alone = Show(Detach(control, field), variant);
                            Measure(alone, field, view);
                            alone.Close();
                        }
                        else
                        {
                            Measure(window, field, view);
                        }
                    }
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static void Measure(Window window, TextBox field, string view)
    {
        // A dialog, or one of two fields that share a place, may be hidden without its view model.
        foreach (Visual node in field.GetVisualAncestors().Prepend(field))
        {
            node.IsVisible = true;
        }

        bool search = field.Classes.Contains("search");
        Border? frame = search
            ? field.GetVisualAncestors().OfType<Border>().First(static border => border.BorderThickness != default)
            : null;

        // The other field that shares the place in one view is not there beside this one.
        foreach (TextBox other in ((Panel)field.Parent!).Children.OfType<TextBox>().Where(other => other != field))
        {
            other.IsVisible = false;
        }

        // A dialog focuses its first field when it opens: at rest nothing has the focus.
        Unfocus(window);
        window.MouseMove(new Point(1, window.Height - 1));
        Dispatcher.UIThread.RunJobs();
        Assert.False(field.IsFocused);
        AssertNoFrame(view, "rest", field);
        AssertRestFrame(view, window, frame);
        Point[] atRest = Places(field);

        window.MouseMove(field.TranslatePoint(new Point(field.Bounds.Width / 2, field.Bounds.Height / 2), window)!.Value);
        Dispatcher.UIThread.RunJobs();
        Assert.True(field.IsPointerOver, $"{view}: the pointer is not on the field.");
        AssertNoFrame(view, "hover", field);
        AssertRestFrame(view, window, frame);
        Assert.Equal(atRest, Places(field));

        Assert.True(field.Focus(NavigationMethod.Tab));
        Dispatcher.UIThread.RunJobs();
        AssertNoFrame(view, "hover and focus", field);
        Assert.Equal(atRest, Places(field));

        window.MouseMove(new Point(1, window.Height - 1));
        Dispatcher.UIThread.RunJobs();
        AssertNoFrame(view, "focus", field);
        Assert.Equal(atRest, Places(field));
        if (frame is not null)
        {
            Assert.Equal(Colour(window, "Nx.Accent"), Drawn(frame.BorderBrush));
        }

        field.Text = "Tìm";
        Dispatcher.UIThread.RunJobs();
        Point[] typedInFocus = Places(field);
        Unfocus(window);
        Assert.False(field.IsFocused);
        Assert.Equal(typedInFocus, Places(field));
        AssertRestFrame(view, window, frame);

        field.IsEnabled = false;
        Dispatcher.UIThread.RunJobs();
        AssertNoFrame(view, "disabled", field);
        field.IsEnabled = true;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Unfocus(Window window)
    {
        _ = window.FocusManager.Focus(null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void AssertNoFrame(string view, string state, TextBox field)
    {
        Border inner = field.GetVisualDescendants().OfType<Border>().Single(static part => part.Name == "PART_BorderElement");

        Assert.True(Drawn(inner.Background).A == 0, $"{view}: a fill inside the field at {state}: {Drawn(inner.Background)}.");
        Assert.True(Drawn(inner.BorderBrush).A == 0, $"{view}: a frame colour inside the field at {state}: {Drawn(inner.BorderBrush)}.");
        Assert.True(inner.BorderThickness == default, $"{view}: a frame inside the field at {state}: {inner.BorderThickness}.");
    }

    private static void AssertRestFrame(string view, Window window, Border? frame)
    {
        if (frame is null)
        {
            return;
        }

        // A dialog draws the stronger line.
        bool dialog = frame.GetVisualAncestors().OfType<Control>().Any(DialogBehavior.GetIsDialog);
        string key = dialog ? "Nx.BorderStrong" : "Nx.Border";
        Color drawn = Drawn(frame.BorderBrush);
        Assert.True(Colour(window, key) == drawn, $"{view}: the frame at rest is {drawn}, not {key}.");
    }

    // Where the frame, the icon, the placeholder and the typed text are, from the corner of the window.
    private static Point[] Places(TextBox field)
    {
        TopLevel top = TopLevel.GetTopLevel(field)!;
        List<Visual> parts = [field, field.GetVisualDescendants().OfType<TextPresenter>().Single()];
        parts.AddRange(field.GetVisualDescendants().OfType<TextBlock>().Where(static part => part.Name == "PART_Placeholder" && part.IsEffectivelyVisible));
        if (field.Parent is Grid row)
        {
            parts.AddRange(row.Children.OfType<PathIcon>());
        }

        Point[] places = [.. parts.Select(part => part.TranslatePoint(default, top)!.Value)];

        // A search field keeps no room of its own: its text starts where the field does.
        if (field.Classes.Contains("search"))
        {
            Assert.Equal(places[0].X, places[1].X, 0.01);
        }

        return places;
    }

    private static Color Colour(Window window, string key)
    {
        Assert.True(window.TryFindResource(key, window.ActualThemeVariant, out object? brush), key);
        return Drawn((IBrush)brush!);
    }

    private static Color Drawn(IBrush? brush)
        => brush switch
        {
            null => default,
            ISolidColorBrush solid => solid.Color,
            _ => throw new InvalidOperationException("Not a solid brush."),
        };

    private static Window Show(Control content, ThemeVariant variant)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, RequestedThemeVariant = variant });
        Uri palette = new("avares://Nx.UI.Components/Themes/ThemeResources.axaml");
        window.Resources.MergedDictionaries.Add(new ResourceInclude(palette) { Source = palette });
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
        window.Content = content;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static List<TextBox> Fields(Control view)
    {
        List<TextBox> fields = [];
        Collect(view, fields);
        return fields;

        static void Collect(ILogical node, List<TextBox> found)
        {
            if (node is TextBox box && s_classes.Any(classes => classes.All(box.Classes.Contains)))
            {
                found.Add(box);
            }

            if (node is Button { Flyout: Flyout { Content: ILogical content } })
            {
                Collect(content, found);
            }

            foreach (ILogical child in node.GetLogicalChildren())
            {
                Collect(child, found);
            }
        }
    }

    // Takes what the flyout around the field holds out of it.
    private static Control Detach(Control view, TextBox field)
    {
        foreach (Button button in view.GetLogicalDescendants().OfType<Button>())
        {
            if (button.Flyout is Flyout { Content: Control content } flyout && field.GetLogicalAncestors().Contains(content))
            {
                flyout.Content = null;
                return content;
            }
        }

        throw new InvalidOperationException("The field is in no flyout.");
    }

    // The class of each view that uses one of the classes, and how many of its fields do.
    private static Dictionary<string, int> UsingViews([CallerFilePath] string here = "")
    {
        DirectoryInfo? root = new FileInfo(here).Directory;
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Nx.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        XName classAttribute = XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml");
        Dictionary<string, int> views = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root.FullName, "ui", "Nx.UI.Components"), "*.axaml", SearchOption.AllDirectories))
        {
            XElement markup = XDocument.Load(file).Root!;
            int uses = markup.DescendantsAndSelf()
                .Where(static element => element.Name.LocalName == "TextBox")
                .Select(static element => ((string?)element.Attribute("Classes") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Count(static used => s_classes.Any(classes => classes.All(used.Contains)));
            if (uses > 0)
            {
                views.Add((string)markup.Attribute(classAttribute)!, uses);
            }
        }

        return views;
    }
}
