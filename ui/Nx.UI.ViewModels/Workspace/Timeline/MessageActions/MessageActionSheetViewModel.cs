// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>
/// The sheet of actions on one message of a narrow layout. It follows the row it was opened on, and closes when that row
/// leaves the timeline or has no actions any more, so that nothing of a message taken back stays on screen.
/// </summary>
public sealed partial class MessageActionSheetViewModel : ObservableObject
{
    private readonly ObservableRangeList<TimelineEntryViewModel> _rows;

    /// <summary>Creates the sheet over the rows of the timeline.</summary>
    public MessageActionSheetViewModel(ObservableRangeList<TimelineEntryViewModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _rows = rows;
    }

    /// <summary>True while the sheet is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>The row the sheet is about; null while it is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    [NotifyPropertyChangedFor(nameof(HasPreviewPicture))]
    public partial MessageEntryViewModel? Entry { get; set; }

    /// <summary>What the message says, or the name of its file when it has no text.</summary>
    public string PreviewText => this.Entry switch
    {
        null => string.Empty,
        { IsPlaceholderBody: true } row => row.PlaceholderText,
        { HasVisibleBodyText: true } row => string.Concat(row.BodySpans.Select(static s => s.Text)),
        { } row => row.AttachmentDisplayFileName,
    };

    /// <summary>True when the message carries a picture that can be shown beside the preview.</summary>
    public bool HasPreviewPicture => this.Entry is { ShowRenderedImagePreview: true, AttachmentImageBytes.Length: > 0 };

    /// <summary>Opens the sheet on <paramref name="row"/>.</summary>
    public void Open(MessageEntryViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.Entry = row;
        this.IsOpen = true;
    }

    /// <summary>Closes the sheet.</summary>
    [RelayCommand]
    private void Close() => this.IsOpen = false;

    partial void OnIsOpenChanged(bool value)
    {
        _rows.CollectionChanged -= this.OnRowsChanged;
        if (value)
        {
            _rows.CollectionChanged += this.OnRowsChanged;
        }
        else
        {
            this.Entry = null;
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (this.Entry is not { } shown)
        {
            return;
        }

        MessageEntryViewModel? now = _rows.OfType<MessageEntryViewModel>().FirstOrDefault(row => Equals(row.RowKey, shown.RowKey));
        if (now is { HasMessageActions: true })
        {
            this.Entry = now;
        }
        else
        {
            this.IsOpen = false;
        }
    }
}
