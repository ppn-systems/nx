// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Framework.Injection;
using Nalix.Hosting;
using Nalix.Runtime.Middleware.Standard;
using Nalix.Runtime.Throttling;
using Nx.Abstractions.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Middleware;
using Nx.Handlers.Session;
using Nx.Host.Internal;

namespace Nx.Host.Composition;

/// <summary>Configures the packet dispatch middleware chain.</summary>
internal static class DispatchPipeline
{
    /// <summary>Registers the per-host limiters and the middleware chain on <paramref name="builder"/>.</summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="registry">The connection registry.</param>
    /// <param name="logger">The host logger.</param>
    /// <param name="permissionResolver">The optional member permission resolver.</param>
    internal static void Configure(
        INetworkApplicationBuilder builder,
        ConnectionRegistry registry,
        ILogger logger,
        IMemberPermissionResolver? permissionResolver)
    {
        // Nalix logs the exception object of a handler's fault through the host logger on its own. This replaces the logger
        // it was given; Nx code keeps the unwrapped one.
        _ = builder.UseLogger(new FaultRedactingLogger(logger));
        _ = builder.ConfigureDispatchOptions(o =>
        {
            // The limiters are per host: a process-wide per-address bucket would leak lockout state between hosts in one process.
            // The bucket is registered first because PolicyRateLimiter resolves TokenBucketLimiter from InstanceManager in its constructor.
            TokenBucketLimiter bucket = new();
            InstanceManager.Instance.Register(bucket);
            PolicyRateLimiter policy = new();
            InstanceManager.Instance.Register(policy);
            _ = o.WithMiddleware(new PermissionMiddleware())
                 .WithMiddleware(new PipelineFaultMiddleware(logger))
                 .WithMiddleware(new ProtocolGateMiddleware(registry, logger))
                 .WithMiddleware(new RateLimitMiddleware(policy, bucket))
                 .WithMiddleware(new RequestTimeLimitMiddleware(logger))
                 .WithMiddleware(new OrganizationScopeMiddleware(registry, logger, permissionResolver))
                 .WithErrorHandling((ex, opcode) =>
                     logger.DispatchFault(Guid.CreateVersion7(), opcode, FaultDescription.Describe(ex)));
        });
    }
}
