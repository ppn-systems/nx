// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Nx.UI.Components.Views.Customers.Record;

/// <summary>
/// The record of one customer: care, phone, tags, who is in charge, channels, export and merge. On a phone the number
/// and then the care, with the next task first, stand above the rest.
/// </summary>
public partial class CustomerRecordView : UserControl
{
    /// <summary>Creates the view.</summary>
    public CustomerRecordView()
    {
        this.InitializeComponent();
        this.CustomerRecordRoot.Classes.CollectionChanged += (_, _) => this.Order();
        this.Order();
        this.CustomerRecordPhoneCopy.Click += (_, _) => _ = this.CopyPhoneAsync();

        // The mark of a copy belongs to the number that was copied.
        this.CustomerRecordPhone.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                this.ShowCopied(false);
            }
        };
    }

    private void Order()
    {
        Control[] order = this.CustomerRecordRoot.Classes.Contains("touch")
            ?
            [
                this.CustomerRecordError, this.CustomerRecordNoConversation, this.CustomerRecordPhoneRow, this.CustomerRecordCare,
                this.CustomerRecordIdentity, this.CustomerRecordDetails, this.CustomerRecordPanels,
            ]
            :
            [
                this.CustomerRecordError, this.CustomerRecordNoConversation, this.CustomerRecordIdentity, this.CustomerRecordPhoneRow,
                this.CustomerRecordDetails, this.CustomerRecordCare, this.CustomerRecordPanels,
            ];
        Avalonia.Controls.Controls body = this.CustomerRecordBody.Children;
        for (int i = 0; i < order.Length; i++)
        {
            int at = body.IndexOf(order[i]);
            if (at != i)
            {
                body.Move(at, i);
            }
        }
    }

    private async Task CopyPhoneAsync()
    {
        string? number = this.CustomerRecordPhone.Text;
        if (string.IsNullOrEmpty(number) || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(number).ConfigureAwait(true);
        this.ShowCopied(this.CustomerRecordPhone.Text == number);
    }

    private void ShowCopied(bool copied)
    {
        this.CustomerPhoneCopyIcon.IsVisible = !copied;
        this.CustomerPhoneCopiedIcon.IsVisible = copied;
    }
}
