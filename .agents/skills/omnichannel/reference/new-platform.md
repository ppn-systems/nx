# Adding a platform

D15 (c) says: a new platform changes only one table row, one `satellites/Nx.Connector.<Platform>` project on the shared runtime, one subclass of the shared outbound delivery contract test, and zero changes to the `omni_inbound_event` and outbound tables. The code today needs more files than that; the list below is what the tree requires, and every item beyond (c) is a difference between code and decision, reported to the owner in the drift list. Do not read the list as a wider permission: add nothing that names a platform outside these places, and declare all of it in the prompt.

## Contracts

- A member in `ChannelKind` (a wire value: it changes `wire-dto-manifest.v1.txt`).
- A capabilities class in `contracts/Nx.Contracts.Omnichannel/Capabilities/Platforms`, listed once in `ChannelCapabilitiesTable`. `ChannelCapabilitiesTableTests` fails until every kind has exactly one row and one pinned copy of it in the test.

## Clients

- A row in the app's `ChannelPresentationTable` (`ui/Nx.UI.Core/Channels`) with its badge, logo asset, brush and name string in both resx files.
- A row in the portal's `ChannelPresentationTable` (`wasm/Nx.Web.ViewModels/Screens/Omnichannel`) with its linking text keys in both portal resx files.

## Connector

- `satellites/Nx.Connector.<Platform>`: an AOT executable on `Nx.Satellites.Runtime`. Copy the structure of an existing connector's `Program.cs`: it builds its stores by hand, checks the database role with `PostgresRuntimeRoleGuard` and refuses to run with a privileged role outside Development.
- Outbound: implement `IMessageSender` and drive it with the runtime's delivery loop. Inbound: write the neutral `InboundEventPayload` through the inbound event store; the database trigger notifies the Host.
- Media goes through `Nx.Satellites.Http` (guarded download) and `Nx.Satellites.Media`.
- Logging through `Internal/Logging.cs`; never pass an exception to a log call.
- A platform linked by an access token needs no server code, only capability and presentation rows.

## Tests

- `tests/satellites/Nx.Connector.<Platform>.Tests` with a subclass of `OutboundDeliveryContractTests` and one of `OutboundAttachmentContractTests`.
- Five architecture guards list today's platform names literally and do not cover a third until they are extended: `InboundNeutralityGuardTests`, `ConnectorRuntimeStructureTests`, `ChannelKindSwitchGuardTests`, `ClientChannelKindGuardTests`, `ChannelKindProductionGuardTests`. Extend them in the same PR.

## Solutions, CI and deploy

See "Adding a project" in `deploy-and-ci`: solution files, the CI shard list, the Windows job, a Dockerfile, the satellite smoke list and bake file, a compose service behind its own profile, the feature resolution script and the package workflow.

## Database

No change to the inbound, outbound or connector-command tables. One known exception needs a migration and therefore its own decision: a webhook platform that resolves an external account id across the deployment, because the existing unique index is specific to Facebook Pages. A webhook also needs the owner amendment of D3 first.
