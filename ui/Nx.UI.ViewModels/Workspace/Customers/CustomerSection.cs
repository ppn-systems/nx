// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The parts of the customers section, and the one place where they are told of each moment of the workspace. A new part
/// is a property here, told in the methods below, and a column of the table of moments in the tests.
/// </summary>
internal sealed class CustomerSection : IAsyncDisposable
{
    /// <summary>
    /// Makes the list, the book, the details of a record and the number on the tab, which it counts at once. The steps and
    /// the card of a conversation are made before them and are the section's from here on.
    /// </summary>
    public CustomerSection(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        Func<OmnichannelPermissionSet> permissions,
        Func<Guid, ConversationRoomItem?> room,
        Action<Guid, Action<byte[]>> requestAvatar,
        Action<string> late,
        CustomerStageCatalog stages,
        CustomerCareViewModel care,
        CustomerRecordViewModel record,
        CustomerWrites writes)
    {
        this.Stages = stages;
        this.CustomerCare = care;
        this.Customers = new CustomerListViewModel(
            session,
            dispatcher,
            localization,
            time,
            navigation,
            stages,
            permissions,
            room,
            record,
            requestAvatar,
            late,
            writes);
        this.CustomerBook = new CustomerBookViewModel(
            session,
            dispatcher,
            localization,
            time,
            navigation,
            stages,
            permissions,
            this.Customers,
            room,
            requestAvatar);
        this.RecordDetails = new CustomerDetailsViewModel(session, dispatcher, localization, time, navigation, record, permissions);
        this.CustomerDue = new CustomerDueBadge(session, dispatcher, localization, time, permissions);
        this.CustomerDue.Reload();
    }

    /// <summary>The pipelines and their steps.</summary>
    public CustomerStageCatalog Stages { get; }

    /// <summary>The sales care card of the open customer.</summary>
    public CustomerCareViewModel CustomerCare { get; }

    /// <summary>The customers in care.</summary>
    public CustomerListViewModel Customers { get; }

    /// <summary>The book of all customers.</summary>
    public CustomerBookViewModel CustomerBook { get; }

    /// <summary>Birthday, e-mail and gender in the record of a customer.</summary>
    public CustomerDetailsViewModel RecordDetails { get; }

    /// <summary>The number on the tab of the section.</summary>
    public CustomerDueBadge CustomerDue { get; }

    /// <summary>The member's rights changed.</summary>
    public void PermissionsChanged()
    {
        this.Stages.Reload();
        this.CustomerCare.Follow();
        this.CustomerDue.Reload();
        this.Customers.OnPermissionsChanged();
        this.CustomerBook.OnPermissionsChanged();
        this.RecordDetails.OnPermissionsChanged();
    }

    /// <summary>The connection came back: pushes may have been missed.</summary>
    public void Reconnected()
    {
        this.Stages.Reload();
        this.CustomerCare.Reload();
        this.CustomerDue.Reload();
        this.Customers.Reload();
        this.CustomerBook.Reload();
        this.RecordDetails.Reload();
    }

    /// <summary>The connection went.</summary>
    public void Disconnected()
    {
        this.Customers.ShowDisconnected();
        this.CustomerBook.ShowDisconnected();
    }

    /// <summary>The customer conversations are withheld, or back.</summary>
    public void AccessChanged(bool withheld)
    {
        this.Customers.OnAccessChanged(withheld);
        this.CustomerBook.OnAccessChanged(withheld);
    }

    /// <summary>A conversation the member can no longer see.</summary>
    public void ConversationGone(Guid conversationId)
    {
        this.Customers.OnConversationGone(conversationId);
        this.CustomerBook.OnConversationGone(conversationId);
    }

    /// <summary>The app's lock covers the workspace: what was read of the customers goes, and is read again after it.</summary>
    public void SetLocked(bool locked)
    {
        this.Customers.SetLocked(locked);
        this.CustomerBook.SetLocked(locked);
        this.RecordDetails.SetLocked(locked);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        this.CustomerCare.Dispose();
        this.RecordDetails.Dispose();
        this.CustomerBook.Dispose();
        this.Customers.Dispose();
        this.CustomerDue.Dispose();
        this.Stages.Dispose();
        return ValueTask.CompletedTask;
    }
}
