# 398 — Required dependencies and routing rules in Domain

> **Type:** refactor
> **Scope:** server
> **Depends on:** none (387, 389, 396 and 397 edit some of the same services; merge `master` before the final push)
> **Declared paths:**
> - `server/Nx.Application/**`, `server/Nx.Host/{Composition,Omnichannel,Configuration}/**`, `server/Nx.Host/Startup.cs`: only constructors and composition
> - `server/Nx.Domain/Omnichannel/Routing/**`, `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs`
> - `tests/server/**`: constructor calls, test composition, the routing double and new tests

## Findings

- Verified: many services take a dependency as `= null` and silently skip work without it: read receipts, clearing the history for a new member (a privacy rule), push invalidation, audit, routing. A forgotten argument is not noticed.
- Verified: `ChatComposition` falls back to `memberDirectory as IOrganizationStore` and `realtime as IRoomPresenceNotifier`. That cast works only with test doubles.
- Verified: `PostgresAutoAssignStore` holds the unreplied cap and the load-balanced order, which are business rules. `RoutingEligibility` in Domain has the cap already.
- Hypothesis: `InMemoryRoutingStore` repeats both rules, and `RetentionOptions` repeats the numbers of `RetentionPolicy.Defaults`.

## Tasks

1. Make every service dependency required in `Nx.Application` and in the composition, and remove the casts. Where a feature may really be off (no storage or no Messenger key configured), keep a nullable parameter without a default value, or an explicit disabled implementation, and log it once at start.
2. Create one pure picker in Domain for the cap and the load-balanced order; use it in the store and in the double. Locking and the saved cycle stay in the store.
3. Use the policy defaults in `RetentionOptions`.
4. Delete tests that only check what happens when a dependency is missing.

## Constraints

- Production behaviour does not change. Read the production composition first and list in the PR every dependency that it does not pass today.

## Definition of done

- [ ] No service constructor in `Nx.Application` has a default value for a store, notifier, writer or registry.
- [ ] Domain tests cover the picker: cap, equal load, never assigned, nobody eligible.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Folder moves and changes to SQL.
