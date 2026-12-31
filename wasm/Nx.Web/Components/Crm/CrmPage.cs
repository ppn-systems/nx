// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Session;

namespace Nx.Web.Components.Crm;

/// <summary>A page of customers: it drops them from memory as soon as the right to read them is gone.</summary>
public abstract class CrmPage : ReconnectingPage
{
    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        this.Session.Changed += this.OnAccessChanged;
    }

    /// <summary>Drops every customer the page holds.</summary>
    protected abstract void Forget();

    /// <summary>Renders again after the screen changed on its own.</summary>
    protected void OnScreenChanged() => _ = this.InvokeAsync(this.StateHasChanged);

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Session.Changed -= this.OnAccessChanged;
        }

        base.Dispose(disposing);
    }

    private void OnAccessChanged()
    {
        if (!this.Session.Can(AdminPermissions.ConversationRead))
        {
            _ = this.InvokeAsync(this.Forget);
        }
    }
}
