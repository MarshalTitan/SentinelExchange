# Sentinel Exchange

## Vendor travel

Find vendors now prefers eligible local counters and groups outstanding, affordable list items by the actual shop and physical NPC location. It excludes gated offers from grouping. Distance is straight-line, without a pathfinding guarantee. Zone changes refresh rankings and fares. Existing payment approvals, limits and batch intervals still apply.

Confirm the exact merchant, fare and departure within eight seconds. The optional teleport requires an idle Lifestream provider with a working busy check. Exchange reserves activity and navigation for that one request, releases on a ready arrival, and never retries a failed or unconfirmed trip. A timeout after 45 seconds releases ownership. Check your location before retrying. Walking to the merchant remains manual outside an authorized Workshop order.

During a confirmed trip, the read-only `Sentinel.SentinelExchange.Navigation.State.v1` endpoint reports external teleport ownership to Hub. It excludes the merchant, fare and destination and returns no data in privacy mode or after release.

## 0.3.0.0 · Vendor discovery and Workshop handoff

Open **Hub → Exchange → Find vendors**, choose **Find vendors** inside Exchange, or use `/sexchange vendors 901` with an item ID or name. Switch **Item search** to **NPC stock** to search by NPC ID or name. The browser groups identical offers and supports fixed locations, no known access gates and affordability filters. Broad matches display the first 500 offers. Narrow the search to see more. An unknown access rule or price is never treated as proof of access or a free item.

- With Item Vendor Location absent, use **Sentinel → Find Vendors** in supported item menus. **Settings** controls menu and optional tooltip visibility per character. Right-click supported Exchange icons or pick **Find vendors** from a reward. When Item Vendor Location is active, its own menu, tooltip and highlight controls take precedence.
- Compare bundle prices, affordability, required payments, map coordinates, aetherytes and overlapping shopping stops. The market comparison uses only the latest observed local listing sample for the same item and quality, before tax. Samples expire after two minutes. Exchange cannot make Market Board purchases.
- Use **Map**, **Flag** or **Copy** to share a location. **Highlight** marks the nearby NPC and supported visible gil shop row for three minutes. **Teleport** shows the estimated fare and requires a second click within eight seconds. It calls Lifestream and flags the merchant. Walk the last leg. **Workshop** opens the matching recipe browser. **Add to list** saves a bundle without ordering it. Choose **Details** for additional quantities and currencies.
- Automatic gil purchases require an explicitly authorized Workshop order. Workshop owns movement, verifies arrival, releases movement and approves each payment against the active character, shortage and budget. Exchange rechecks that approval, the nearby NPC and unlocked row, exact quantity, unit price, stack size, space, wallet and spending settings. Each issued ticket is saved before a single callback. Only an immediately created dialog tied to the same shop, transaction, item and quantity can be confirmed. Other prompts remain untouched.
- A purchase completes only on exact bag and gil changes. On interruption the ticket blocks spending until reconciliation. Exchange can recognize exact changes for five minutes after ticket creation if no later payment interfered. Review uncertain outcomes in **History** and Workshop before continuing. Do not retry an uncertain purchase. Stopping does not undo a payment already submitted.
- Automatic material purchasing covers fixed, direct or identifiable TopicSelect gil retailers selling stackable NQ materials with a single unit yield and no known gate. Housing, non-fixed or unknown locations, conditional stock, scripted dialogue, unresolved branches, unique items, HQ, barter, multi-reward bundles, currencies other than gil and inaccessible rows are excluded. Scrip restocking remains a separately approved workflow described below.
- Shared appearance settings use SentinelCore 0.11.0.1. Existing character budgets, lists, receipts, local window placement and overlay preferences are retained.

See the [vendor integration review](VENDORS.md) for coverage, IPC and validation limits.

## MappingTheRealm in 0.2.0.3

Exchange works independently. For automatic delivery and scrip restocking, use Sentinel Workshop 0.2.1.0 or later with Lifestream and MappingTheRealm.

Open **Plugins → MappingTheRealm**. If MTR is missing, use **Copy Puni.sh repository** to add `https://love.puni.sh/ment.json` to Dalamud and install [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) 2.0 or later. Once installed, the card shows **Open Settings** and indicates when MTR needs enabling or updating in Dalamud.

Workshop verifies arrival at the selected counter and releases movement. Exchange checks that travel has ended before accepting an automatic ticket and again before submission. The existing live authorization, NPC, wallet, stock, cap and spending checks still apply. If interrupted, review inventory and outstanding prompts before retrying. Standalone shopping and map flags do not start travel.

Install **Sentinel Exchange** from the [Sentinel Dalamud repository](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json). Open it with `/sexchange`. Hub, Workshop and all other Sentinel plugins are optional. Appearance offers Modern 3 Obsidian by default and Modern 2. Lists, wishlists, tracker placement, spending settings and receipts are local to each character.

## Find a reward

- **Wallet** shows the current character's currencies and inventory tokens. Gold marks a balance at the configured cap warning. Select **Rewards** beside a currency to see its uses. **Affordable unlocks** prioritizes currencies near cap and wishlisted items. It only suggests confirmed missing unlocks with enough currency and no copy in the four main bags.
- **Rewards** searches by item, store, NPC or zone. Select the ownership label to inspect the offer. **Missing unlocks** requires a known unlock state. **Almost affordable** means at least 80% of each payment. A held item and a permanent unlock are tracked separately. Unknown ownership stays unknown. **Next offer** changes the price or shop and **Next** cycles through its known vendors.
- Check required quests, ranks, seasonal availability and the live vendor price in game. Affordability only checks amounts. Map and flag buttons require a known location. The nearest aetheryte is an estimate on the same map.
- Item buttons can open Goals, the Workshop recipe browser, Glamour or Atlas. On a token offer, **Copy ID and open Farms** copies the payment item ID to the clipboard and opens Farms. Paste the ID into the active farm's exchange settings and enter the displayed cost. Opening a companion never starts production or shopping.

## Approve a purchase

1. Add a single-payment offer to a shopping list. Set the number of **items**, a cumulative spending limit, and the amount to keep in your wallet. A one-time order subtracts previously verified purchases. Maintain stock subtracts the current bag count. Partial spending requires explicitly enabling the option. Quantities must match the vendor's bundle size.
2. Visit the vendor and open the relevant shop tab yourself. Choose **Review** and check the exact quote. **Submit once** can request a single native purchase at a matching ordinary gil shop or a supported scrip exchange. It requires an unambiguous live row, one item per unit, sufficient space and an exact payment. It never accepts a separate game prompt. Confirm any required prompt yourself after reading it.
3. **Verify manual** starts a 45-second observation window. Make exactly one matching transaction in game. This mode only compares the inventory and currency changes. Avoid moving items or spending currency elsewhere during verification.
4. Every purchase requires review by default. To authorize a list at one vendor, change **Settings → Purchase confirmation** to **Approve list**, then review and approve that specific run. The plugin checks each enabled outstanding row again, in order, and attempts at most one transaction per row. A changed vendor, unavailable row, insufficient funds or missing receipt stops the run. A new run requires new approval. Ordinary Workshop purchase and turn-in requests still need individual review. Automatic delivery uses separate permissions in Workshop.
5. **History** records the actual item and payment changes. Use `/sexchange stop` to cancel a request and stop the list. This cannot withdraw an action already sent to the game. Cancel any remaining game dialog separately. An interrupted delivery blocks the same item until you check the game balances and acknowledge the entry in History. Check list totals before ordering again.

## Appraisals and Workshop

Open **Appraisals** to compare collectability thresholds, payouts, carried items and available scrip capacity. All applicable carried tiers must fit under a known cap. The appraiser must be open. For **Submit once**, select the exact item in the game first. Native submission additionally requires an exact localized selection, a matching appraiser event and only eligible copies of this one collectable type in the four bags. If these checks fail, review the item and use **Verify manual**. Each receipt requires one less item and a matching positive scrip gain. No items are discarded.

The client supplies the catalog through Lumina sheets for gil, special, Grand Company and collectable shops. The currency manager and inventory supply balances. Shop and unlock details vary by client version. Missing mappings, dynamic or special-event stock, incomplete NPC routes and unknown currency caps may restrict coverage. HQ inputs, compound costs and multi-reward bundles are for reference. Standalone browsing offers confirmed Lifestream teleports. Opening a shop manually remains your responsibility outside Workshop. Native vendor and appraiser behavior requires validation in game after API or game updates.

### Automatic deliveries with Workshop

**Exchange 0.1.0.1 and Workshop 0.1.0.2** support supervised collectable deliveries at Revenant’s Toll in Mor Dhona. Exchange remains usable on its own. Workshop handles travel, NPC interaction and the return to the inn. Exchange selects the approved row in the open shop and verifies each receipt.

1. Complete **Inscrutable Tastes**, attune to Revenant’s Toll and load Exchange, Lifestream and MappingTheRealm 2.0+. Check the item and payout in **Appraisals**. Move any pre-existing copies of that collectable out of your main bags before starting a fresh order.
2. In Workshop, set **Gather + craft turn-ins** to **Until scrip cap** for a fixed-quantity collectable order and choose **Gather + craft**. For a scrip farming profile, enable **Automatic turn-ins in Mor Dhona** instead. Check your free-slot reserve. Workshop makes a trip when the next yield would use reserved space and again for the final batch. **Keep in bags** leaves ordinary crafted orders out of this flow. Travel may cost gil.
3. Exchange checks the NPC, item, carried count, minimum collectability and available scrip capacity. Every carried copy of the target must qualify. Other collectable types can stay in your bags during automatic delivery. Exchange submits one copy at a time and verifies both the item loss and the actual scrip gain. Workshop can resume crafting after the outstanding batch is verified.
4. **Automatic spending is optional.** If the next payout could overflow, Workshop waits for room. Spend scrips yourself and close the shop to continue, or configure an approved reward before starting.

To enable spending, choose **Rewards** in Workshop and pick a supported item for the same scrip currency. Set **Quantity**, **Total spend limit** and **Minimum balance**, then enable **Authorize this shopping entry** and **Allow automatic scrip purchases**. Choose **Spend ·** followed by the list name in **Gather + craft turn-ins**. For a profile, select the list and enable **Spend scrips on approved rewards in this list**.

Choose **Avoid cap** to make room before overflow. A trigger set for the end of a batch cannot help if you reach the cap sooner. Existing scrips above the reserve can be spent. The spending limit applies across runs.

Automatic purchases are limited to an exact, single-price scrip offer at the nearby Scrip Exchange. Each unit must yield one stackable, non-unique item with no unlock action. HQ offers and bundles are excluded. A transaction can buy 1–99 items. Larger targets require **Allow partial purchases**. Leave space for the reward and respect the free-slot setting in Exchange. A locked tab, changed price or insufficient room can stop the purchase.

Exchange can confirm only a new item exchange dialog opened directly by the approved purchase at the matching shop. It leaves delayed, unrelated or unverified prompts and generic yes/no questions to you. Check the quantity, price and item before confirming anything manually. If the operation times out or is interrupted, stop Workshop, check the bag and wallet changes against **History** in Exchange and inspect the pending receipt in Workshop’s **Shopping lists** before restarting. Never submit the same purchase or hand-in again while the first is unresolved.

## Local APIs

- `Sentinel.SentinelExchange.Summary.v1` returns up to two recently read currency balances with the active shopping list number, list size and saved rewards. Pending transactions take priority, followed by the selected currency, outstanding list prices, gil and Poetics. Custom list names stay private. A Hub poll can request a wallet scan with Exchange closed. It cannot approve or execute a transaction. Stale or unread balances are unavailable.
- `Sentinel.SentinelExchange.OpenVendorResults.v1` accepts a native item ID and opens the Find vendors page. `Sentinel.SentinelExchange.DrawHub.v1` renders a section inside an active Hub child on the UI thread.
- `Sentinel.SentinelExchange.Lookup.v1` takes a native item ID as `uint`, opens the reward browser and returns whether the command was accepted.
- `Sentinel.SentinelExchange.Order.v1` accepts and returns a JSON string on the framework thread. It requires an active character. Allow the game data index to finish loading first. Read requests never authorize a purchase.

| Op | Inputs | Result |
| --- | --- | --- |
| vendors | Item or Npc, optional Currency, Shop, Territory and Offset | Up to 128 ranked sources with total count. X/Y/Z are world positions. MapX/MapY are display coordinates. AutoBuy indicates supported shop type only. |
| material | Unique GUID Id, Item, Shop, Npc, Currency, Territory, Cost, Yield, Quantity, Limit, Reserve, ExpectedHeld | One verified ordinary gil order with live Workshop approval |
| search | Optional Item, Search, Shop, Currency, Territory, Offset, RestockOnly | Total and Rows with single-payment offers, vendor identity, location, Cost, Yield, Held, Owned, Balance and Cap. RestockOnly filters for supported Mor Dhona rewards and reports AutoBuy eligibility |
| appraisals | Item | Rows with Shop, Currency, Low, Mid, High, First, Second and Third |
| deliveryInfo | Item | Verified Mor Dhona appraisal route, NPC, currency, tiers, balance and cap, or Loading or Failed |
| balance | Currency | Balance and nullable Cap |
| buy | Unique GUID Id, Item, Currency, Shop, Quantity, exact total Limit, optional Reserve | Pending review or refusal |
| turnin | Unique GUID Id, Item, Currency, Shop, Quantity of 1, optional MinRating | Pending review or refusal |
| deliver | Unique GUID Id, Item, Currency, Shop, Npc, ExpectedHeld, Quantity of 1, MinRating | One automatic appraisal on a matching active Workshop order |
| restock | Unique GUID Id, Item, Currency, Shop, Npc, ExpectedHeld, Quantity, exact total Limit, Reserve | One automatic reward purchase on a matching active Workshop order |
| status, cancel | Existing GUID Id | Current or terminal receipt |

The `deliver` and `restock` operations require live approval through `Sentinel.SentinelWorkshop.ApproveExchange.v1`. Exchange sends the transaction ID, item, shop, NPC, currency, direction, held count, quantity, rating, reserve and payment limit as JSON and requires a positive boolean response. A lookup, old receipt or general list approval grants no automatic permission. The automatic selection window is 20 seconds. After dispatch, Exchange waits up to 45 seconds for inventory and currency changes.

A request can move from Accepted to Purchasing or TurningIn and then Completed. Refusals include InsufficientCurrency, CurrencyCapped, InventoryFull, VendorUnavailable, Cancelled and Failed. Check Id, Status, Review, Quantity, Spent and Earned before advancing. Reuse the original Id to query or cancel uncertain work. Exchange persists accepted requests before dispatch, holds the shared Sentinel activity lease during verification and never replays an interrupted action. Never retry an uncertain delivery with a fresh ID.

## Build and check

Use .NET 10 and the Dalamud API 15 development libraries on Windows. Set `DALAMUD_HOME` for a nonstandard location.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

Tests exercise synthetic offers, cap and reserve boundaries, ownership, quantity limits, duplicate requests, interrupted transactions, character isolation and native ImGui rendering. In game, first compare a small gil purchase, a single scrip purchase and a single appraisal with the native shop and receipt. Test wrong tabs, a full inventory, a cap boundary, an interrupted request and switching characters. Validate the map flag and companion buttons before approving a list.

For Workshop integration, start with a small collectable order and enough scrip room. Check the automatic job tab, exact item selection, one receipt per turn-in, return to the inn and completion of the final batch. Repeat near the cap with spending disabled, then with one low-cost approved reward. Verify the price, reserve, bag changes and receipt before increasing quantities. Test a mismatched held count, a low-rated copy, a locked shop tab, an unrelated prompt and a reload with a transaction outstanding. Confirm none causes an unapproved action or replay.

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [GatherBuddy Reborn's appraiser UI observations](https://github.com/FFXIV-CombatReborn/GatherBuddyReborn) and [ADS shop protocol notes](https://github.com/McVaxius/ADS/blob/main/docs/SHOP_PURCHASING.md). Exchange has no runtime dependency on those plugins.

## Version 0.2.0.0 · Currency planning

Open **Planner** or use `/sexchange planner`. Select a currency to see estimated time to cap, the active shopping list, spending history and optional Roster comparisons. A zero budget disables the extra spending ceiling. A currency reserve still applies. A nonzero maximum is cumulative for verified Exchange purchases since budget setup or the last confirmed reset. This applies to Workshop requests as well as Exchange. The normal purchase controls, reserves and confirmation requirements remain in effect. Budgets never authorize a purchase.

The roadmap uses the number of whole bundles needed and compares offers only within the same currency. Confirm access, prerequisites and current stock before buying. Cap and affordability forecasts use net observed changes over short intervals with at least ten minutes of evidence. This includes any spending or other balance changes between samples. Set an optional expected reward per run to estimate remaining runs. No arbitrary duty yield or unlock state is assumed.

Hub can request evidence-based suggestions, check approved transactions and stop pending work. Recommendations cannot start a purchase. Opening the embedded Exchange controls gives you the same manual approvals as the standalone window. A submitted action can still complete in the game. Preference backup contains only tracker dimensions, warning threshold and bag space reserve. Rewind, Inventory and Roster integrations are optional.

## 0.3.0.1 · Appearance

When opened in Hub, Exchange now uses Hub’s theme and scale for the vendor and shopping panels.
