// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the attachment card: one click one action, no document placeholder canvas, native launches only in the Shell platform layer.</summary>
public sealed class AttachmentCardStructureTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void AttachmentPreviewControl_HasNoDocumentPlaceholderCanvas()
    {
        string view = Read("ui", "Nx.UI.Components", "Controls", "AttachmentPreviewControl.axaml");

        Assert.DoesNotContain("ShowDocumentPlaceholderCard", view, StringComparison.Ordinal);
        Assert.DoesNotContain("<Ellipse", view, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(view, "Height=\"172\""));
        string videoElement = view[view.IndexOf("x:Name=\"VideoCard\"", StringComparison.Ordinal)..];
        Assert.True(videoElement.IndexOf("Height=\"172\"", StringComparison.Ordinal) < videoElement.IndexOf("</Button>", StringComparison.Ordinal));
        Assert.Equal(1, CountOf(view, "x:Name=\"AttachmentOpenRow\""));
    }

    [Fact]
    public void MessageEntryViewModel_DoesNotDeclareDocumentPlaceholder()
    {
        string vm = Read("ui", "Nx.UI.ViewModels", "Timeline", "MessageEntryViewModel.cs");

        Assert.DoesNotContain("ShowDocumentPlaceholderCard", vm, StringComparison.Ordinal);
    }

    [Fact]
    public void PrimaryAttachmentCardAction_DoesNotExecuteFolderCommand()
    {
        string vm = Read("ui", "Nx.UI.ViewModels", "Timeline", "MessageEntryViewModel.cs");
        int start = vm.IndexOf("PrimaryAttachmentCardActionAsync", StringComparison.Ordinal);
        int end = vm.IndexOf("private async Task<bool> TryOpenVideoAsync", StringComparison.Ordinal);

        Assert.True(start >= 0 && end > start);
        Assert.DoesNotContain("OpenAttachmentFolderCommand", vm[start..end], StringComparison.Ordinal);
    }

    [Fact]
    public void ViewLayer_DoesNotLaunchProcessesDirectly()
    {
        foreach (string project in new[] { "Nx.UI.Components", "Nx.UI.ViewModels", "Nx.UI.Core" })
        {
            string dir = Path.Combine(RepositoryLayout.Root, "ui", project);
            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
                    && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            {
                string text = File.ReadAllText(file);
                Assert.DoesNotContain("Process.Start", text, StringComparison.Ordinal);
                Assert.DoesNotContain("explorer.exe", text, StringComparison.Ordinal);
            }
        }

        string[] lines = File.ReadAllLines(Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Platform", "DesktopFilePickerService.cs"));
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Contains("\"explorer.exe\"", StringComparison.Ordinal))
            {
                continue;
            }

            for (int j = i; j < Math.Min(lines.Length, i + 4); j++)
            {
                Assert.DoesNotContain("UseShellExecute = true", lines[j], StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void DesktopFilePickerService_RevealIsSingleFlight()
    {
        string service = Read("app", "Nx.Shell", "Platform", "DesktopFilePickerService.cs");

        Assert.Contains("Interlocked.CompareExchange", service, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(service, "Process.Start("));
    }
}
