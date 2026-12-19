// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.Privacy;

[JsonSerializable(typeof(PrivacyAckRecord))]
internal sealed partial class PrivacyAckJsonContext : JsonSerializerContext;
