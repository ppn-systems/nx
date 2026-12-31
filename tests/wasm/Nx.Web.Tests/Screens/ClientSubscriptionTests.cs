// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class ClientSubscriptionTests
{
    private readonly List<string> _heard = [];
    private readonly Source _first = new("first");
    private readonly Source _second = new("second");

    [Fact]
    public void AfterAttachingToAnotherClient_APushOfTheFirstDoesNothing()
    {
        using ClientSubscription<Source> subscription = this.Create();
        subscription.Attach(this._first);
        subscription.Attach(this._second);

        this._first.Push();
        this._second.Push();

        Assert.Equal(["second"], this._heard);
        Assert.Same(this._second, subscription.Client);
    }

    [Fact]
    public void TheSameClient_IsSubscribedOnce()
    {
        using ClientSubscription<Source> subscription = this.Create();
        subscription.Attach(this._first);
        subscription.Attach(this._first);

        this._first.Push();

        Assert.Equal(["first"], this._heard);
        Assert.Equal(1, this._first.Subscribed);
    }

    [Fact]
    public void Dispose_EndsThePushes_AndALaterAttachOfTheSameClientDoesNotStartThemAgain()
    {
        ClientSubscription<Source> subscription = this.Create();
        subscription.Attach(this._first);

        subscription.Dispose();
        subscription.Attach(this._first);
        this._first.Push();

        Assert.Empty(this._heard);
        Assert.Equal(1, this._first.Disposed);
    }

    [Fact]
    public void Detach_ForgetsTheClient_SoTheSameOneIsSubscribedAgain()
    {
        using ClientSubscription<Source> subscription = this.Create();
        subscription.Attach(this._first);

        subscription.Detach();

        Assert.Null(subscription.Client);
        this._first.Push();
        Assert.Empty(this._heard);
        subscription.Attach(this._first);
        this._first.Push();
        Assert.Equal(["first"], this._heard);
        Assert.Equal(1, this._first.Disposed);
    }

    private ClientSubscription<Source> Create() => new(source => source.Subscribe(this._heard));

    private sealed class Source(string name)
    {
        private List<string>? _listener;

        public int Subscribed { get; private set; }

        public int Disposed { get; private set; }

        public IDisposable Subscribe(List<string> listener)
        {
            this.Subscribed++;
            this._listener = listener;
            return new Handle(this);
        }

        public void Push() => this._listener?.Add(name);

        private sealed class Handle(Source source) : IDisposable
        {
            public void Dispose()
            {
                source.Disposed++;
                source._listener = null;
            }
        }
    }
}
