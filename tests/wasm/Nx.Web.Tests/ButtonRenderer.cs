// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace Nx.Web.Tests;

/// <summary>
/// A renderer that remembers the click handler of one button and clicks it, or the submit handler of the one form shown.
/// </summary>
[SuppressMessage("Usage", "BL0006", Justification = "No public API raises a DOM event on a rendered element.")]
internal sealed class ButtonRenderer(IServiceProvider services, ILoggerFactory loggers, string buttonId) : Renderer(services, loggers)
{
    private ulong _handler;
    private ulong _submit;

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    public Task RenderAsync<TComponent>()
        where TComponent : IComponent
        => this.RenderAsync<TComponent>(ParameterView.Empty);

    public Task RenderAsync<TComponent>(ParameterView parameters)
        where TComponent : IComponent
        => this.RenderRootComponentAsync(this.AssignRootComponentId(this.InstantiateComponent(typeof(TComponent))), parameters);

    public Task ClickAsync()
        => this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(this._handler, null, new MouseEventArgs()));

    public Task SubmitAsync()
        => this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(this._submit, null, EventArgs.Empty));

    protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
    {
        RenderTreeFrame[] frames = renderBatch.ReferenceFrames.Array;
        for (int i = 0; i < renderBatch.ReferenceFrames.Count; i++)
        {
            if (frames[i].FrameType == RenderTreeFrameType.Attribute && frames[i].AttributeName == "onsubmit")
            {
                this._submit = frames[i].AttributeEventHandlerId;
            }

            if (frames[i].FrameType != RenderTreeFrameType.Element || frames[i].ElementName != "button")
            {
                continue;
            }

            bool signOut = false;
            ulong handler = 0;
            for (int j = i + 1; j < renderBatch.ReferenceFrames.Count && frames[j].FrameType == RenderTreeFrameType.Attribute; j++)
            {
                signOut |= (frames[j].AttributeName == "id") && ((frames[j].AttributeValue as string) == buttonId);
                if (frames[j].AttributeName == "onclick")
                {
                    handler = frames[j].AttributeEventHandlerId;
                }
            }

            if (signOut)
            {
                this._handler = handler;
            }
        }

        return Task.CompletedTask;
    }
}
