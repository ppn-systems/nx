# 695 — Money on the customer card reads like money

- **Type:** improvement, app (desktop and phone); the owner finds the amount "too raw" for a sales tool
- **Scope:** how the amount of a deal is shown and typed, and what a customer has bought so far. No server, wire or store change.
- **Depends on:** 680 (customer care card), merged
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/Omnichannel/`, `ui/Nx.UI.Components/{Views/Details,Behaviors,Themes}/`, `ui/Nx.UI.Core/{Localization,Resources}/`, `ui/Nx.UI.Showcase/`, `tests/app/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `CustomerCareViewModel.NeedText` joins the need and the amount to one plain line, "Gói 150 nhân sự · 45.000.000": no unit, no weight, no word for what the number is.
- The won editor and the need editor show a bare number field. An agent types all six to eight digits.
- The history writes the amount as the last part of a grey line.
- `CustomerCareText.TryReadPasted` takes `VND`, `đ` and `d`, not the sign `₫` (U+20AB) that this prompt starts to show, so a copied amount would be refused.
- The card already holds the closed deals of the customer; what somebody has bought so far is not said anywhere.

## Decided

1. **One place** writes money: `CustomerCareText`. Full form `45.000.000 ₫` (no-break space before the sign); short form for narrow places `45 triệu`, `1,25 tỷ`, `850.000 ₫` below one million; in English `45M ₫`, `1.25B ₫`. The short form never rounds to another value than it says: when two decimals do not hold the amount exactly, use the full form. 688 (customers screen) will use both.
2. **Open deal:** two parts, not one line. The need as text; under it a quiet label "Giá trị dự kiến" on the left and the amount on the right, semibold and one step larger than the text beside it, in the primary text colour (no green, no red: nothing is paid yet). Without an amount that row is not there; without a need the amount row stands alone. A tap on either opens the editor with the caret in the field that was tapped.
3. **Typing:** the field shows `₫` at its right end, inside the frame, not part of the text. While fewer than seven digits are typed, up to three one-tap suggestions stand below: the typed number times 1.000, 10.000 … as far as it gives a usual amount (45 → 45.000 ₫, 450.000 ₫, 4.500.000 ₫, 45.000.000 ₫: choose the three most useful and say in the PR which rule you took). None for an empty field or 0, none above 13 digits. A suggestion is a button with an accessible name and can be reached by keyboard. Never change what was typed by itself.
4. The number keyboard opens on the phone, if the field does not ask for it yet.
5. **Có đơn:** the label of the field is "Giá trị đơn".
6. **History:** a won deal shows its amount semibold at the right end of its row, full form; a lost one keeps it in the grey line.
7. **Bought so far:** when the customer has at least one won deal, one line above the history: "Đã mua 2 lần · 90 triệu". It counts only won deals with what the card already holds. If the server's page of closed deals can be cut off, do not show a wrong total: leave the line away when the page is full. The folded card does not get it.
8. Long values: 13 digits and a 200-character need break or shrink nothing at the panel's narrowest width and on a 360 px phone. The amount never wraps in the middle.
9. Screen reader: the row says label, amount and "đồng", once.
10. The blue palette stays. Texts short, no parentheses, both resx files.

## Definition of done

- Tests for both forms and both languages with their edges (0, 999.999, 1.000.000, an amount two decimals cannot hold, 13 digits), the suggestions, a pasted `45.000.000 ₫`, the total with none, one, several and a full page, realtime change of the amount while the editor is open (existing behaviour stays).
- Headless view tests: the row's parts, which field gets the caret, a suggestion by keyboard, the narrow widths.
- Pictures in one PR comment, light and dark, desktop and 360 px phone: open deal with need and amount, amount only, typing with suggestions, `Có đơn`, history with the total.

## Verification

`Nx.UI.Tests` by filter (care, brand of texts, snapshots of the card), `Nx.Architecture.Tests`.
