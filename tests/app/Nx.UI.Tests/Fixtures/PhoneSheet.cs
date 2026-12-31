// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Nx.UI.Components.Views.Filters;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Fixtures;

/// <summary>A phone's filter sheet in a window of its own, for a test that hosts one view and not the workspace.</summary>
internal static class PhoneSheet
{
    public static FilterSheetView Show(WorkspaceViewModel vm, double width = 390, double height = 844)
    {
        FilterSheetView sheet = new() { DataContext = vm };
        Window host = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = sheet }).Themed();
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        host.Styles.Add(new StyleInclude(styles) { Source = styles });
        host.Show();
        Dispatcher.UIThread.RunJobs();
        return sheet;
    }
}
