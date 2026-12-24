# 599: correcting a customer's name does not delete their phone number

**Type:** fix (client)
**Scope:** the editor for a customer's details.
**Depends on:** nothing open. Prompt 584 changes which conversations are listed.
**Declared paths:**
- `ui/Nx.UI.ViewModels/Workspace/` (`CustomerInfoViewModel` and the class that starts its load)
- `ui/Nx.UI.Components/Views/` (the view of the customer's details)
- `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `tests/app/Nx.UI.Tests/`
- `docs/execution/599-an-edit-keeps-the-phone-number.md`

## Findings

1. The phone number of a customer is not part of the conversation list; it arrives with `LoadDetailsAsync` after the conversation was opened. A load that fails or is refused by the rate limit is ignored.
2. `BeginEditCustomerInfo` copies what is there into the input. A load that ends while the member edits does not fill it.
3. `SaveCustomerInfoAsync` always sends the field, and an empty one means "delete" to the server. An agent who corrects a name right after opening the conversation, or after a failed load, deletes a number a colleague typed or the system found in a message. Nothing says so.

## Decided

- The editor saves only after the details of this customer were loaded in this session. Opening it before starts or joins the load; the fields are there, the save button waits, and a failed load shows a line with "Try again".
- A load that ends while the member edits fills each field the member has not touched, and leaves the others.
- Emptying a number that was shown and saving still deletes it.
- A change of the conversation during the load never fills the editor of another customer.
- No wire change.

## Definition of done

- [ ] With a slow load: edit the name, the load ends, save: the command carries the number. With a failed load: no command can be sent, the line shows, and after "Try again" it works.
- [ ] A touched number is not overwritten; an untouched one is filled; a number emptied on purpose is deleted.
- [ ] Another conversation is opened during the load: its editor holds its own data.
- [ ] A second edit after a save works without a stale value.
- [ ] The line and the waiting button are tested through the view. Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11, D17 (no number in a log). Skills `avalonia-client`, `omnichannel`, `testing`.

## Verification

`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- Two agents who edit the same customer at once.
