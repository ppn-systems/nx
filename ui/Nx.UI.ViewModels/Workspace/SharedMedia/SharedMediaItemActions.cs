// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Routes the shared-media item context menu to existing host actions. Holds delegates only; every
/// delegate is optional and the matching menu item is hidden when it is <see langword="null"/>.
/// </summary>
public sealed class SharedMediaItemActions
{
    /// <summary>Creates the routing object.</summary>
    /// <param name="localization">Localization used for menu labels.</param>
    /// <param name="copyText">Copies text (a link URL) to the clipboard.</param>
    /// <param name="copyImage">Copies the image of a message (message id) to the clipboard.</param>
    /// <param name="forward">Opens the forward flow for a message (message id).</param>
    /// <param name="saveToDevice">Saves an attachment to the device (message id, object id, file name, inline bytes).</param>
    /// <param name="deleteForMe">Removes a message from this device only (message id).</param>
    public SharedMediaItemActions(
        LocalizationService localization,
        Func<string, Task>? copyText = null,
        Func<Guid, Task>? copyImage = null,
        Action<Guid>? forward = null,
        Func<Guid, Guid, string, byte[]?, Task>? saveToDevice = null,
        Action<Guid>? deleteForMe = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        this.Localization = localization;
        this.CopyText = copyText;
        this.CopyImage = copyImage;
        this.Forward = forward;
        this.SaveToDevice = saveToDevice;
        this.DeleteForMe = deleteForMe;
    }

    /// <summary>Localization used for menu labels.</summary>
    public LocalizationService Localization { get; }

    /// <summary>Copies text to the clipboard.</summary>
    public Func<string, Task>? CopyText { get; }

    /// <summary>Copies a message image to the clipboard.</summary>
    public Func<Guid, Task>? CopyImage { get; }

    /// <summary>Opens the forward flow for a message.</summary>
    public Action<Guid>? Forward { get; }

    /// <summary>Saves an attachment to the device.</summary>
    public Func<Guid, Guid, string, byte[]?, Task>? SaveToDevice { get; }

    /// <summary>Removes a message from this device only.</summary>
    public Action<Guid>? DeleteForMe { get; }
}
