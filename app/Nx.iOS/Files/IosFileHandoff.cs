// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CoreGraphics;
using Foundation;
using Nx.Shell.Platform.Files.Abstractions;
using UIKit;

namespace Nx.iOS.Files;

/// <summary>
/// Shows a copy with the system preview, else with the "open in" menu. Saving goes through the document export picker of
/// the save dialog, so there is no download folder to write to. Nothing is logged.
/// </summary>
public sealed class IosFileHandoff : IPhoneFileHandoff
{
    private readonly Func<UIViewController?> _rootProvider;

    // Held while the preview or menu is on screen: UIKit keeps neither the controller nor its delegate alive.
    private PreviewHost? _host;

    /// <summary>Creates the handoff over the root view controller of the app.</summary>
    public IosFileHandoff(Func<UIViewController?> rootProvider)
    {
        ArgumentNullException.ThrowIfNull(rootProvider);
        _rootProvider = rootProvider;
    }

    /// <inheritdoc />
    public string CopiesDirectory
        => Path.Combine(
            NSSearchPath.GetDirectories(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User, true)[0],
            "handoff");

    /// <inheritdoc />
    public async Task<bool> OpenAsync(string copyPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(copyPath);
        return await Dispatcher.UIThread.InvokeAsync(() => this.Present(copyPath), DispatcherPriority.Normal, ct);
    }

    /// <inheritdoc />
    public Task<bool> TrySaveToDownloadsAsync(string fileName, byte[] data, CancellationToken ct) => Task.FromResult(false);

    private bool Present(string copyPath)
    {
        // Nothing can be shown from the background: nothing opened, and the member is told on return.
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
        {
            return false;
        }

        // A menu still open from the previous file would otherwise be the controller the next one is shown on.
        _host?.DismissMenu();

        UIViewController? top = _rootProvider();
        while (top?.PresentedViewController is { } presented)
        {
            top = presented;
        }

        if (top?.View is not { } view)
        {
            return false;
        }

        UIDocumentInteractionController controller = UIDocumentInteractionController.FromUrl(NSUrl.FromFilename(copyPath));
        PreviewHost host = new(top, controller);
        controller.Delegate = host;
        _host = host;
        // An iPad hangs the menu on this rectangle: a small one at the centre, not the whole view.
        CGRect centre = new(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1);
        return controller.PresentPreview(true) || controller.PresentOptionsMenu(centre, view, true);
    }

    private sealed class PreviewHost(UIViewController presenter, UIDocumentInteractionController shown) : UIDocumentInteractionControllerDelegate
    {
        public void DismissMenu() => shown.DismissMenu(false);

        public override UIViewController ViewControllerForPreview(UIDocumentInteractionController controller) => presenter;
    }
}
