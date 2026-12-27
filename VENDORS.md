# Vendor integration review

Exchange uses its own catalog and shopping engine. We reviewed [Item Vendor Location 3.0.1.0 by electr0sheep and Nuko](https://github.com/electr0sheep/ItemVendorLocation/tree/3b16124dc150654137c68c030227e11852922784), including the [Unlicense](https://github.com/electr0sheep/ItemVendorLocation/blob/3b16124dc150654137c68c030227e11852922784/LICENSE.md), lookup tables, item context resolution, tooltip handling, result filters, menu highlights, NPC highlights and [IPC](https://github.com/electr0sheep/ItemVendorLocation/blob/3b16124dc150654137c68c030227e11852922784/ItemVendorLocation/IPC/ItemVendorLocation.cs). No external assets, binaries or vendor data files are bundled.

## Coverage and coexistence

The reviewed IVL version combines sheet data, event layers, submap resolution and manual exceptions for unusual menu structures. Its native menu and highlight features include additional exchange menus, handling for glamour and optional chat plugins. Exchange reads its own gil, special, Grand Company and collectable shop data, resolves NPC handler chains, and supplements Level placements with event layer NPCs. It identifies housing staff where the employment list links them. Unmapped stock, unusual custom handlers, unidentified temporary NPCs and unverified floors can have gaps. Check the map in the game before travelling.

The Exchange menu uses native inventory targets, direct recipe and Market Board targets, and supported default menus with a valid hovered item. Some item links, glamour previews and third-party menus provide no usable item ID. Use the vendor search field in those cases. Hover summaries default off. The standalone highlight draws noninteractive markers, leaving native nodes untouched. The row overlay requires an ordinary visible gil shop bound to the selected NPC. Search does not change targets.

When IVL publishes its availability endpoint, Exchange yields its native context menu, hover summaries and highlight overlays. The standalone browser and Workshop still work. Exchange probes these optional functions locally.

| Function | Input | Use |
| --- | --- | --- |
| HasVendors | Item ID | Check whether an IVL record exists |
| GetItemVendors.V2 | Item ID | Show up to four additional location summaries |
| GetVendorLocation.V2 | NPC ID | Show the known map position, housing or non-fixed status |
| GetVendorItems | NPC ID | Compare the reverse lookup stock count |
| OpenVendorResults | Item ID | Explicitly open IVL's full results window |

V2 coordinates describe a map. They do not supply a world elevation, price or authorization, so they cannot become automatic destinations. Unsupported IPC falls back to the Exchange catalog. No direct IVL installation or game session was available for the source review.

## Verification

The Windows validation job restores locked dependencies, compiles the plugin against Dalamud API 15 and runs synthetic catalog, approval, recovery, budget, receipt, theme and embedded Hub tests. The package step compares the plugin assembly in the ZIP with the tested build. These checks cannot validate native menu bindings or a server response.

For in-game verification, compare the same item from each supported menu with IVL enabled and disabled. Confirm that searching leaves the character and wallet unchanged. Verify known item, NPC, map, currency and shop data. Compare affordable quantities with the shop and verify mixed-currency and housing entries. Test a low-value permitted order, including cancellation and restart while waiting for a receipt. Check that selecting the wrong NPC, changing the price or shortage, opening an unrelated prompt, losing travel ownership or exhausting a budget never authorizes a second payment.
