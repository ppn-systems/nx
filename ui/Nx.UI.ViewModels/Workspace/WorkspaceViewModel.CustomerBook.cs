// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>The book of all customers, the third view of the customers section.</summary>
    public CustomerBookViewModel CustomerBook { get; }

    /// <summary>Birthday, e-mail and gender in the record of a customer.</summary>
    public CustomerDetailsViewModel RecordDetails { get; }

    /// <summary>The app's lock covers the workspace: what was read of the book goes, and is read again after it.</summary>
    public void SetCustomerBookLocked(bool locked)
    {
        this.CustomerBook.SetLocked(locked);
        this.RecordDetails.SetLocked(locked);
    }

    private (CustomerBookViewModel Book, CustomerDetailsViewModel Details) CreateCustomerBook()
    {
        CustomerBookViewModel book = new(
            _session,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            _stageCatalog,
            () => _session.OmnichannelPermissions ?? Core.Omnichannel.OmnichannelPermissionSet.Empty,
            this.Customers,
            _cache.FindRoom,
            this.RequestAvatar);
        CustomerDetailsViewModel details = new(
            _session,
            _dispatcher,
            _loc,
            _time,
            this.Navigation,
            this.Customers.Record,
            () => _session.OmnichannelPermissions ?? Core.Omnichannel.OmnichannelPermissionSet.Empty);
        return (book, details);
    }

    private void DisposeCustomerBook()
    {
        this.RecordDetails.Dispose();
        this.CustomerBook.Dispose();
    }

    // The same moments as the list of customers in care, after it.
    private void OnCustomerPermissionsChanged()
    {
        this.Customers.OnPermissionsChanged();
        this.CustomerBook.OnPermissionsChanged();
        this.RecordDetails.OnPermissionsChanged();
    }

    private void ShowCustomersDisconnected()
    {
        this.Customers.ShowDisconnected();
        this.CustomerBook.ShowDisconnected();
    }

    private void ReloadCustomers()
    {
        this.Customers.Reload();
        this.CustomerBook.Reload();
        this.RecordDetails.Reload();
    }

    private void OnCustomerConversationGone(Guid conversationId)
    {
        this.Customers.OnConversationGone(conversationId);
        this.CustomerBook.OnConversationGone(conversationId);
    }

    private void OnCustomerAccessChanged(bool withheld)
    {
        this.Customers.OnAccessChanged(withheld);
        this.CustomerBook.OnAccessChanged(withheld);
    }
}
