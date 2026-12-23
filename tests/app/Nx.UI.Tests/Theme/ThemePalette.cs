// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Nx.UI.Tests.Theme;

/// <summary>The colours of <c>ThemeResources.axaml</c>, read from the file so that a test sees what ships.</summary>
internal sealed class ThemePalette
{
    private static readonly XNamespace s_x = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace s_ui = "https://github.com/avaloniaui";

    private ThemePalette()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
        {
            directory = directory.Parent;
        }

        this.Root = directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        XElement root = XDocument.Load(Path.Combine(this.Root, "ui", "Nx.UI.Components", "Themes", "ThemeResources.axaml")).Root!;
        foreach (XElement theme in root.Descendants(s_ui + "ResourceDictionary").Where(static e => e.Attribute(s_x + "Key") is not null))
        {
            this.Themes[theme.Attribute(s_x + "Key")!.Value] = Colors(theme.Elements());
            this.ThemeKeys[theme.Attribute(s_x + "Key")!.Value] = Keys(theme.Elements());
        }

        this.Shared = Colors(root.Elements());
        this.SharedKeys = Keys(root.Elements());
        foreach (XElement gradient in root.Elements(s_ui + "LinearGradientBrush"))
        {
            this.Gradients[gradient.Attribute(s_x + "Key")!.Value] =
                [.. gradient.Elements(s_ui + "GradientStop").Select(static stop => Parse(stop.Attribute("Color")!.Value))];
        }
    }

    public static ThemePalette Instance { get; } = new();

    public string Root { get; }

    public Dictionary<string, Dictionary<string, Rgba>> Themes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, HashSet<string>> ThemeKeys { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, Rgba> Shared { get; }

    public HashSet<string> SharedKeys { get; }

    public Dictionary<string, Rgba[]> Gradients { get; } = new(StringComparer.Ordinal);

    public Rgba Color(string theme, string key)
        => this.Themes[theme].TryGetValue(key, out Rgba themed) ? themed : this.Shared[key];

    private static Dictionary<string, Rgba> Colors(IEnumerable<XElement> elements)
        => elements.Where(static e => e.Name == s_ui + "SolidColorBrush")
            .ToDictionary(static e => e.Attribute(s_x + "Key")!.Value, static e => Parse(e.Attribute("Color")!.Value), StringComparer.Ordinal);

    private static HashSet<string> Keys(IEnumerable<XElement> elements)
        => new(elements.Select(static e => e.Attribute(s_x + "Key")?.Value).OfType<string>(), StringComparer.Ordinal);

    private static Rgba Parse(string text)
    {
        uint value = uint.Parse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgba(
            text.Length == 9 ? (byte)(value >> 24) : (byte)255,
            (byte)(value >> 16),
            (byte)(value >> 8),
            (byte)value);
    }
}

/// <summary>One colour with its alpha.</summary>
internal readonly record struct Rgba(byte A, byte R, byte G, byte B)
{
    /// <summary>The opaque colour seen when this one is drawn over <paramref name="below"/>.</summary>
    public Rgba Over(Rgba below)
    {
        double alpha = this.A / 255.0;
        byte Mix(byte top, byte bottom) => (byte)Math.Round((top * alpha) + (bottom * (1 - alpha)));
        return new Rgba(255, Mix(this.R, below.R), Mix(this.G, below.G), Mix(this.B, below.B));
    }

    /// <summary>WCAG 2.1 contrast ratio of two opaque colours.</summary>
    public static double Contrast(Rgba first, Rgba second)
    {
        double a = first.Luminance();
        double b = second.Luminance();
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Distance of two opaque colours in CIELAB (CIE76): hue and chroma count, not only lightness.</summary>
    public static double Distance(Rgba first, Rgba second)
    {
        (double l1, double a1, double b1) = first.Lab();
        (double l2, double a2, double b2) = second.Lab();
        return Math.Sqrt(Math.Pow(l1 - l2, 2) + Math.Pow(a1 - a2, 2) + Math.Pow(b1 - b2, 2));
    }

    /// <summary>Angle in degrees between the CIELAB hues of two colours, however light or strong each is.</summary>
    public static double HueDifference(Rgba first, Rgba second)
    {
        (_, double a1, double b1) = first.Lab();
        (_, double a2, double b2) = second.Lab();
        double degrees = Math.Abs(Math.Atan2(b1, a1) - Math.Atan2(b2, a2)) * 180 / Math.PI;
        return Math.Min(degrees, 360 - degrees);
    }

    private (double L, double A, double B) Lab()
    {
        // sRGB to CIE XYZ under D65, then to L*a*b*.
        double r = Linear(this.R);
        double g = Linear(this.G);
        double b = Linear(this.B);
        static double F(double v) => v > 216.0 / 24389 ? Math.Cbrt(v) : ((24389.0 / 27 * v) + 16) / 116;
        double x = F(((0.4124 * r) + (0.3576 * g) + (0.1805 * b)) / 0.95047);
        double y = F((0.2126 * r) + (0.7152 * g) + (0.0722 * b));
        double z = F(((0.0193 * r) + (0.1192 * g) + (0.9505 * b)) / 1.08883);
        return ((116 * y) - 16, 500 * (x - y), 200 * (y - z));
    }

    private static double Linear(byte channel) => Linear(channel / 255.0);

    private static double Linear(double value)
        => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private double Luminance()
        => (0.2126 * Linear(this.R)) + (0.7152 * Linear(this.G)) + (0.0722 * Linear(this.B));
}
