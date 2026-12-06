# Solar Expanse Faster Cargo Planner

A BepInEx 5 plugin that fixes the mission planner's cargo tab slowing down as cargo grows. Loading
hundreds of modules (commonly crew compartments) used to make each click on **+** take longer than the last,
becoming unbearably slow to plan large missions.

## The cause

Every cargo edit (the **+** / shift-**+** module buttons, removing modules, dragging cargo or
modules onto the planner, buying a module while the planner is open) ends in
`PMTabCargo.SetDataResourcesList` → `ResourcesList.SetData`, which:

1. destroys every cargo row, then
2. instantiates a new row prefab for every cargo item, and for each one
   - blocks every earlier module row and scans the row list again (`OnClickAddSpecial`, `RefreshAddMulti`),
   - fills the module dropdown, which checks the module's selection list once per row that holds it
     (`GetAvailableModulesForCargo` → `Facility.IsAllSelectedFromOtherDropDown`, list `RemoveAll` + `Contains`),
   - totals crew and cargo mass over the whole list (`HowMuchCrew`, `CargoCurrent` via `InvokeFreeSpaceChange`),
   - then calls `ResorceRow.SetData` **a second time** and adds the row to `listResorces` twice.

So one click costs n prefab instantiations plus O(n²) list work, and filling a ship with n modules
costs O(n³).

## The fix

`ResourcesList.SetData` is replaced, during cargo edits only, by an incremental version with one
rule: **a row is kept if its cargo item is still in the list and it is a locked module row**. Every
module row except the last is locked (dropdown, crew slider and delete button disabled), so it cannot
have changed since it was built. Everything else is rebuilt exactly as the game builds it: resource
rows (editable, and re-clamped to what is on the planet), the last module row (the one the player
uses), and rows for new cargo. Code outside the row loop mirrors the original line by line.

Kept rows also get what the full rebuild would have refreshed on them: their position in the list,
and the space-station warning, which depends on the whole cargo (computed once, not per row).

The full rebuild still runs when:

- the refresh is not a cargo edit (opening the tab, picking a spacecraft, a preset, editing a
  cyclical mission) — those paths clear all module dropdown selections first, so rows must be rebuilt
  to re-register them;
- any kept row has lost its dropdown selection (the same reset, detected as a safety net);
- the cargo set or tab differs from the one shown, or nothing could be kept;
- anything throws: the incremental pass hands every live row back to the original method, which
  rebuilds from scratch.

## Config

`BepInEx/config/com.mod.solarexpanse.fastercargoplanner.cfg`

| key | default | |
| --- | --- | --- |
| `General.ReuseCargoRows` | `true` | turn off for the game's original behaviour, to compare |
| `Diagnostics.LogTimings` | `false` | log each refresh's time and how many rows were kept / built |

## Steam Workshop

The game's built-in mod tool (Mods menu) uploads the whole `BepInEx/plugins/SolarExpanseFasterCargoPlanner/`
folder, so the build installs there and that folder holds only the DLL and the preview image.

- **Title** comes from the `BepInPlugin` name ("Faster Cargo Planner") and is set only on the first upload.
- **Preview** is `workshop/SolarExpanseFasterCargoPlanner.png`. The uploader finds it by the DLL's base
  name, and it must stay under 1 MB. Regenerate it with `python workshop/make_preview.py`.
- **Description** is set to just `Version: x.y.z` by the uploader. Paste `workshop/description.bbcode`
  into the Workshop page afterwards.

## Build

```powershell
dotnet build src\mod -c Release
```

Installs to `BepInEx\plugins\SolarExpanseFasterCargoPlanner\`. Override the game path with
`SOLAR_EXPANSE_ROOT`.
