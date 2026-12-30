// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace Nx.Web.Tests;

/// <summary>One element of a rendered page. Static markup is kept as text.</summary>
internal sealed class DomNode(string tag)
{
    public string Tag { get; } = tag;

    public Dictionary<string, object?> Attributes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ulong> Handlers { get; } = new(StringComparer.Ordinal);

    public List<DomNode> Children { get; } = [];

    public StringBuilder OwnText { get; } = new();

    public string? ReferenceId { get; set; }

    public string Text => this.OwnText + string.Concat(this.Children.Select(static c => c.Text));

    public string? Attribute(string name) => this.Attributes.TryGetValue(name, out object? value) ? value?.ToString() : null;

    public bool Has(string name) => this.Attributes.TryGetValue(name, out object? value) && value is not false;

    public bool HasClass(string name) => this.Attribute("class")?.Split(' ').Contains(name, StringComparer.Ordinal) == true;

    public IEnumerable<DomNode> All() => this.Children.SelectMany(static c => c.All()).Prepend(this);
}

/// <summary>A renderer whose page can be read as elements and sent the events a browser would send.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "No public API reads a rendered element or raises its events.")]
internal sealed class DomRenderer : Renderer
{
    private Exception? _failure;
    private int _root;
    private IComponent? _page;

    public DomRenderer(IServiceProvider services, IJSRuntime js)
        : base(services, NullLoggerFactory.Instance)
        => this.ElementReferenceContext = new WebElementReferenceContext(js);

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    public Task ShowAsync<TPage>(Dictionary<string, object?>? parameters = null)
        where TPage : IComponent
        => this.Dispatcher.InvokeAsync(async () =>
        {
            this._page = this.InstantiateComponent(typeof(TPage));
            this._root = this.AssignRootComponentId(this._page);
            await this.RenderRootComponentAsync(
                this._root, parameters is null ? ParameterView.Empty : ParameterView.FromDictionary(parameters)).ConfigureAwait(true);
            this.ThrowIfFailed();
        });

    /// <summary>Gives the shown page other parameters, as the router does when only the address changes.</summary>
    public Task SetAsync(Dictionary<string, object?> parameters)
        => this.Dispatcher.InvokeAsync(async () =>
        {
            await this.RenderRootComponentAsync(this._root, ParameterView.FromDictionary(parameters)).ConfigureAwait(true);
            this.ThrowIfFailed();
        });

    public async Task<IReadOnlyList<DomNode>> NodesAsync()
        => await this.Dispatcher.InvokeAsync(() =>
        {
            this.ThrowIfFailed();
            DomNode document = new("#document");
            this.Read(this._root, document);
            return (IReadOnlyList<DomNode>)[.. document.All()];
        }).ConfigureAwait(false);

    public async Task<DomNode?> FindAsync(Func<DomNode, bool> match) => (await this.NodesAsync().ConfigureAwait(false)).FirstOrDefault(match);

    public async Task<DomNode> ByIdAsync(string id)
        => await this.FindAsync(n => n.Attribute("id") == id).ConfigureAwait(false) ?? throw new InvalidOperationException("No element " + id);

    public Task RaiseAsync(DomNode node, string name, EventArgs args)
        => this.Dispatcher.InvokeAsync(async () =>
        {
            await this.DispatchEventAsync(node.Handlers[name], null, args).ConfigureAwait(true);
            this.ThrowIfFailed();
        });

    /// <summary>The first component of a type on the page, to hand it what only a browser's script would.</summary>
    public async Task<TComponent?> ComponentAsync<TComponent>()
        where TComponent : class, IComponent
        => await this.Dispatcher.InvokeAsync(() => this._page as TComponent ?? this.Component<TComponent>(this._root)).ConfigureAwait(false);

    public Task ClickAsync(DomNode node) => this.RaiseAsync(node, "onclick", new MouseEventArgs());

    public void ThrowIfFailed()
    {
        if (this._failure is not null)
        {
            ExceptionDispatchInfo.Throw(this._failure);
        }
    }

    protected override void HandleException(Exception exception) => this._failure ??= exception;

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;

    private TComponent? Component<TComponent>(int componentId)
        where TComponent : class, IComponent
    {
        ArrayRange<RenderTreeFrame> frames = this.GetCurrentRenderTreeFrames(componentId);
        foreach (RenderTreeFrame frame in frames.Array.Take(frames.Count))
        {
            if (frame.FrameType == RenderTreeFrameType.Component
                && (frame.Component as TComponent ?? this.Component<TComponent>(frame.ComponentId)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void Read(int componentId, DomNode parent)
    {
        ArrayRange<RenderTreeFrame> frames = this.GetCurrentRenderTreeFrames(componentId);
        this.Read(frames.Array, 0, frames.Count, parent);
    }

    private void Read(RenderTreeFrame[] frames, int from, int to, DomNode parent)
    {
        for (int i = from; i < to; i++)
        {
            RenderTreeFrame frame = frames[i];
            if (frame.FrameType == RenderTreeFrameType.Element)
            {
                DomNode node = new(frame.ElementName);
                parent.Children.Add(node);
                this.Read(frames, i + 1, i + frame.ElementSubtreeLength, node);
                i += frame.ElementSubtreeLength - 1;
            }
            else if (frame.FrameType == RenderTreeFrameType.Component)
            {
                this.Read(frame.ComponentId, parent);
                i += frame.ComponentSubtreeLength - 1;
            }
            else if (frame.FrameType == RenderTreeFrameType.Attribute)
            {
                parent.Attributes[frame.AttributeName] = frame.AttributeValue;
                if (frame.AttributeEventHandlerId != 0)
                {
                    parent.Handlers[frame.AttributeName] = frame.AttributeEventHandlerId;
                }
            }
            else if (frame.FrameType == RenderTreeFrameType.ElementReferenceCapture)
            {
                parent.ReferenceId = frame.ElementReferenceCaptureId;
            }
            else if (frame.FrameType == RenderTreeFrameType.Text)
            {
                parent.Children.Add(Leaf(frame.TextContent));
            }
            else if (frame.FrameType == RenderTreeFrameType.Markup)
            {
                parent.Children.Add(Leaf(frame.MarkupContent));
            }
        }
    }

    private static DomNode Leaf(string text)
    {
        DomNode leaf = new("#text");
        _ = leaf.OwnText.Append(text);
        return leaf;
    }
}
