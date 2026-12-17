// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Abstractions.Eyc;

namespace Nx.Application.Identity;

/// <summary>
/// Result returned by <see cref="CachingEycRegistryDecorator.EvaluateExistingSessionAsync"/>.
/// </summary>
public sealed record EycSessionEvaluation(EycSessionVerdict Verdict, EycError? Error);
