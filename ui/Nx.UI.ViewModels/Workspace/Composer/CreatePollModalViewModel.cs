// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// ViewModel for the Create Poll modal launched from the composer <c>...</c> menu.
/// </summary>
public sealed partial class CreatePollModalViewModel : ObservableObject
{
    private const int MaxOptions = 8;
    private readonly LocalizationService _loc;
    private readonly Func<Func<string, Task>> _bindSubmit;
    private Func<string, Task>? _submit;

    /// <summary>Initializes a new <see cref="CreatePollModalViewModel"/>.</summary>
    public CreatePollModalViewModel(
        LocalizationService localization,
        Func<Func<string, Task>> bindSubmit)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(bindSubmit);
        _loc = localization;
        _bindSubmit = bindSubmit;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Editable poll answer choices.</summary>
    public ObservableRangeList<PollOptionInputViewModel> Options { get; } = [];

    /// <summary>True when the Create Poll modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Poll question text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    public partial string Question { get; set; } = string.Empty;

    /// <summary>True when fewer than <see cref="MaxOptions"/> options exist.</summary>
    public bool CanAddOption => this.Options.Count < MaxOptions;

    /// <summary>True when a question and at least 2 non-empty options are filled.</summary>
    public bool CanCreate
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this.Question))
            {
                return false;
            }

            int validOptions = 0;
            for (int i = 0; i < this.Options.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(this.Options[i].Text))
                {
                    validOptions++;
                }
            }

            return validOptions >= 2;
        }
    }

    /// <summary>Opens the poll modal with 2 blank choices.</summary>
    public void Open()
    {
        this.Question = string.Empty;
        this.Options.ReplaceAll(
        [
            new PollOptionInputViewModel(_loc.Format("PollOptionPlaceholderFormat", 1), false, this.NotifyValidity, this.RemoveOption),
            new PollOptionInputViewModel(_loc.Format("PollOptionPlaceholderFormat", 2), false, this.NotifyValidity, this.RemoveOption),
        ]);
        this.OnPropertyChanged(nameof(this.CanAddOption));
        this.OnPropertyChanged(nameof(this.CanCreate));
        _submit = _bindSubmit();
        this.IsOpen = true;
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    [RelayCommand]
    private void AddOption()
    {
        if (this.Options.Count >= MaxOptions)
        {
            return;
        }

        int nextNumber = this.Options.Count + 1;
        this.Options.Add(new PollOptionInputViewModel(
            _loc.Format("PollOptionPlaceholderFormat", nextNumber),
            canRemove: true,
            this.NotifyValidity,
            this.RemoveOption));
        this.UpdateRemoveFlags();
        this.OnPropertyChanged(nameof(this.CanAddOption));
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmCreateAsync()
    {
        if (!this.CanCreate || _submit is not { } submit)
        {
            return;
        }

        StringBuilder sb = new();
        _ = sb.Append(_loc.PollMessagePrefix).Append(' ').AppendLine(this.Question.Trim());
        int index = 1;
        for (int i = 0; i < this.Options.Count; i++)
        {
            string opt = (this.Options[i].Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(opt))
            {
                continue;
            }

            _ = sb.Append(CultureInfo.InvariantCulture, $"{index}. {opt}");
            if (i + 1 < this.Options.Count)
            {
                _ = sb.AppendLine();
            }

            index++;
        }

        this.IsOpen = false;
        await submit(sb.ToString().TrimEnd()).ConfigureAwait(true);
    }

    private void RemoveOption(PollOptionInputViewModel option)
    {
        if (this.Options.Count <= 2)
        {
            return;
        }

        _ = this.Options.Remove(option);
        this.UpdateRemoveFlags();
        this.OnPropertyChanged(nameof(this.CanAddOption));
        this.NotifyValidity();
    }

    private void UpdateRemoveFlags()
    {
        bool allowRemove = this.Options.Count > 2;
        for (int i = 0; i < this.Options.Count; i++)
        {
            this.Options[i].CanRemove = allowRemove;
        }
    }

    private void NotifyValidity() => this.OnPropertyChanged(nameof(this.CanCreate));
}
