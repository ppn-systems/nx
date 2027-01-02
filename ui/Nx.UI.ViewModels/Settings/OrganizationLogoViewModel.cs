// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Settings;

/// <summary>Sets, replaces and removes the organization's logo from Settings.</summary>
public sealed partial class OrganizationLogoViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IFilePickerService _filePicker;

    /// <summary>Initializes a new <see cref="OrganizationLogoViewModel"/>.</summary>
    public OrganizationLogoViewModel(LocalizationService localization, IFilePickerService filePicker)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(filePicker);
        _loc = localization;
        _filePicker = filePicker;
    }

    /// <summary>The shown account's workspace, which holds the name, the logo and the right to change it.</summary>
    [ObservableProperty]
    public partial WorkspaceViewModel? Workspace { get; set; }

    /// <summary>Why the last change did not happen; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = string.Empty;

    /// <summary>Whether <see cref="ErrorText"/> is shown.</summary>
    public bool HasError => this.ErrorText.Length > 0;

    partial void OnWorkspaceChanged(WorkspaceViewModel? value) => this.ErrorText = string.Empty;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ChangeAsync(CancellationToken ct)
    {
        WorkspaceViewModel? workspace = this.Workspace;
        if (workspace is null)
        {
            return;
        }

        PickedMediaFile? file = await _filePicker.PickImageAsync(ct).ConfigureAwait(true);
        if (file is null || !ReferenceEquals(workspace, this.Workspace))
        {
            return;
        }

        await this.RunAsync(workspace, async () =>
        {
            (OpStatus status, Guid objectId) = await workspace.Session.OrganizationProfile.UploadOrganizationLogoAsync(file, ct).ConfigureAwait(true);
            if (status != OpStatus.Ok)
            {
                return status;
            }

            return objectId == Guid.Empty
                ? OpStatus.Fault
                : await workspace.Session.OrganizationProfile.SetOrganizationLogoAsync(objectId, ct).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RemoveAsync(CancellationToken ct)
        => this.Workspace is { } workspace
            ? this.RunAsync(workspace, () => workspace.Session.OrganizationProfile.SetOrganizationLogoAsync(Guid.Empty, ct))
            : Task.CompletedTask;

    private async Task RunAsync(WorkspaceViewModel workspace, Func<Task<OpStatus>> change)
    {
        this.ErrorText = string.Empty;
        OpStatus status;
        try
        {
            status = await change().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            status = OpStatus.Fault;
        }

        if (status != OpStatus.Ok && ReferenceEquals(workspace, this.Workspace))
        {
            string key = nameof(LocalizationService.OrganizationLogoFailed);
            if (status == OpStatus.Forbidden)
            {
                key = nameof(LocalizationService.OrganizationLogoRefused);
            }
            else if (status == OpStatus.Invalid)
            {
                key = nameof(LocalizationService.OrganizationLogoInvalid);
            }

            this.ErrorText = _loc.Get(key);
        }
    }
}
