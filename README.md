# Tk2d Porter

[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=000000)](https://buymeacoffee.com/wagenheimer)

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Unity](https://img.shields.io/badge/Unity-2021.3%2B-blue.svg)](https://unity.com)
[![UPM](https://img.shields.io/badge/UPM-com.wagenheimer.tk2dporter-green.svg)](https://github.com/wagenheimer/UnityTk2dPorter)

Editor tools to migrate [2D Toolkit](https://unikronsoftware.com/2dtoolkit/) (tk2d) content to
native Unity — sprites, buttons, toggles, scrollbars, and TextMeshPro (3D) — without hand-converting
every GameObject or rewriting every referencing script from scratch.

---

## Features

- **Two conversion modes, auto-detected**
  - `Tk2dImageConverter` — tk2d sprites/buttons/toggles/scrollbars → uGUI `Image`/`Button`/`Toggle`/
    `Slider`, for UI content.
  - `Tk2dSpriteRendererConverter` — tk2d sprites → native `SpriteRenderer`, for gameplay/world-space
    content (this is the one most `tk2dSprite` fields in an older game actually need — not
    everything tk2d touched was UI).
  - `Tk2dConversionRouter` — one "Auto-detect" menu command that picks the right converter per
    selected GameObject (already under a `Canvas`? → Image. Otherwise → SpriteRenderer). Force either
    mode explicitly via the two dedicated menu items when the heuristic guesses wrong.
- **Click/toggle wiring is preserved automatically** — tk2d's `tk2dUIItem`/`tk2dUIToggleButton`
  reflection-based `SendMessage(target, methodName)` dispatch is reproduced on the new `Button.onClick`/
  `Toggle.onValueChanged` via a tiny runtime relay (`UIEventRelay`), added and wired automatically
  during conversion. No manual re-wiring of existing click handlers required.
- **Button state merging** — tk2d's common "Off/On/Disabled state child GameObjects" button pattern
  (`tk2dUIHoverDisabledItem`) is merged into a single root `Image` + `Button` with an `Animation`
  transition, auto-assigning any project `AnimatorController` whose name contains "Button".
- **TextMeshPro (3D) → TextMeshProUGUI**, recursively, preserving font/size/color/alignment/spacing.
- **`Tk2dScriptFieldMigrator`** — scans your C# scripts for field DECLARATIONS typed as tk2d
  components and mechanically rewrites just the type token to the uGUI/native equivalent (e.g.
  `public tk2dUIItem btOk;` → `public Button btOk;`). It never touches method bodies, event wiring, or
  property access (`.IsOn`, `.Value`, `.SelectedIndex`, `.Enabled`, `.SetSprite(...)`,
  `GetComponent<tk2dXxx>()`) — those get reported instead, with a Markdown dry-run report and a
  confirmation-gated Apply step.
- **Gameplay components are never silently deleted** — the converters purge orphaned
  `tk2dUI*`-prefixed components after conversion (e.g. leftover `tk2dUIToggleButtonGroup`
  coordinators), but only when the component is actually owned by tk2d. Custom project classes that
  merely follow the `tk2dUI*` naming convention (drag-and-drop, clamping, etc.) are detected by
  their script path and **preserved automatically** — no per-project exclusion list to maintain.
- **tk2d's unit convention is preserved** — tk2d bakes its scale into the mesh (1 texel = 1 world
  unit) instead of using the transform. Converted textures are normalized to
  `Pixels Per Unit = 1` and the sprite's own scale is baked into the transform, so the world size
  stays identical and gameplay code that assigns an absolute `transform.localScale` (e.g. `0.4f`)
  keeps working.
- **UI that behaves like the tk2d camera** — converting a world-space hierarchy to uGUI creates a
  `Screen Space - Overlay` Canvas with `CanvasScaler` set to `Scale With Screen Size` matched to
  height, using the tk2d camera's visible world height as the reference. 1 canvas unit therefore
  equals 1 world unit at **any** resolution, exactly like the tk2d camera did. 9-slice and tiled
  borders get the correct `pixelsPerUnitMultiplier`, and the canvas is rebuilt/re-centered at the end
  of the batch so the layout is already right in the editor.
- **World-space colliders are preserved** — converting a `tk2dSprite` to a `SpriteRenderer` keeps the
  object's collider (custom drag/click code usually queries it); only UI conversion removes it,
  because uGUI hit-tests the RectTransform.
- **No silent runtime breakage from animators** — `tk2dSpriteAnimator` has no 1:1 native equivalent
  (its clips are tk2d sprite-id timelines). Instead of leaving a broken component that throws
  `NullReferenceException`, the tool disables it (kept on the object, reversible) and logs that the
  clips must be recreated as Unity AnimationClips.
- **Robust sprite-sheet writing** — uses the supported `ISpriteEditorDataProvider` API when the 2D
  Sprite Editor package is available (Unity 2023+), falling back to the legacy
  `TextureImporter.spritesheet` API on older editors. Sprites are pre-created per texture in one
  reimport, so converting a 180-sprite hierarchy does not reimport the same atlas 180 times.
- **Prefab instances convert correctly** — the enclosing prefab instance is unpacked at its
  **root** (passing a child to `PrefabUtility.UnpackPrefabInstance` throws, which used to make the
  whole conversion silently convert nothing).
- **`Re-normalize converted UI`** menu — idempotent pass that fixes the 9-slice/tile border scale of
  Images converted by an older version (or by hand).

## Runtime helpers (shipped with the package)

Game code usually calls `tk2dSprite.SetSprite(name)`, `tk2dSpriteAnimator.Play(clip)` and reads
`VisibleAmount`/`ClipRect`. The package ships the runtime pieces those calls need:

| Type | Replaces |
|---|---|
| `Wagenheimer.Tk2dPorter.SpriteLibrary` | name → Sprite lookup behind `SetSprite(name)` |
| `Wagenheimer.Tk2dPorter.AnimationLibrary` + `SpriteClipAnimator` | `tk2dSpriteAnimation` + `tk2dSpriteAnimator` |
| `SpriteLibraryExtensions` | `renderer.SetSprite(name)`, `GetSpriteName()`, `SetVisibleAmount()`, `SetClipRect()` |

Generate the two assets with **Tools → Wagenheimer → Tk2d Porter → Libraries → Generate Sprite +
Animation Libraries** (paths and policies live in **Settings**). Run it before deleting tk2d.
Because of the extension methods, `frontSprite.SetSprite("club_A")` keeps compiling after the field
type changes from `tk2dSprite` to `SpriteRenderer`/`Image`.

## Automation API

`Tk2dMigration` exposes structured entry points so a script or agent can drive the migration without
menu labels or editor selection: `Audit()`, `GenerateLibraries()`, `SnapshotReferences()`,
`ConvertSelection(mode)`, `ConvertPrefab(path, mode)` and `RemapReferences(snapshotPath)`.

---

## Requirements

| Dependency | Version |
|---|---|
| Unity | 2021.3 LTS or newer |
| [2D Toolkit](https://unikronsoftware.com/2dtoolkit/) | Any version — imported manually into your project (`Assets/TK2DROOT` or similar), not a UPM package |
| TextMeshPro | Required for the TextMeshPro → TextMeshProUGUI converter |

---

## Installation

Add the package via the Unity Package Manager **Add package from git URL**:

```
https://github.com/wagenheimer/UnityTk2dPorter.git
```

Or add it manually to `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.wagenheimer.tk2dporter": "https://github.com/wagenheimer/UnityTk2dPorter.git"
  }
}
```
The package also installs [Wagenheimer Package Hub](https://github.com/wagenheimer/UnityPackageHub) as an unpinned dependency, so update checks always use the latest Hub.

---

## Usage

> **Agent / automation:** see [`MIGRATION.md`](MIGRATION.md) for the full
> audit → snapshot → convert → migrate fields → remap → verify runbook, with the
> machine-readable outputs each step produces.

### 0. Migrating a scene end-to-end (recommended order)

Converting the sprites is only half of the migration: destroying a `tk2dUIItem`/`tk2dSprite`
also breaks every serialized field in your scripts that pointed at it, and Unity cannot remap an
object reference when the field's declared type changes. The safe workflow is:

1. **Snapshot tk2d references** — `Tools/Wagenheimer/Tk2d Porter/References/Snapshot tk2d References
   (Selection or Open Scene)`. Writes `Logs/tk2d-refs-<scene>-<date>.json` with every serialized
   field whose declared type is a tk2d component, keyed by `GlobalObjectId` (stable across reparenting).
2. **Convert the content** (scene/prefab) with the converters below.
3. **Migrate the script field types** — `Migrate tk2d Script Fields → uGUI (Dry Run Report)`, review
   it, then `(Apply)`. Recompile and fix the reported API call sites (`.SetSprite`, `.IsOn`,
   `.Enabled`, `.dimensions`, custom drag components, ...).
4. **Remap the references** — `Remap from Latest Snapshot (Open Scene)`. It finds the new
   `Image`/`Button`/`Toggle`/`Slider`/`SpriteRenderer` on the same GameObject and assigns it to the
   migrated field. A Markdown report lists anything that needs a manual fix.

Doing step 3 across the whole project before the scenes are converted will leave the not-yet-converted
scenes with `None` references — snapshot/convert/remap one scene (or the whole game) at a time.

### 1. Convert scene/prefab content

Select one or more GameObjects containing tk2d sprites, then use one of:

```
Tools/Wagenheimer/Tk2d Porter/Convert tk2d → uGUI/Auto-detect (Selection)
Tools/Wagenheimer/Tk2d Porter/Convert tk2d → uGUI/Force UI Image (Selection)
Tools/Wagenheimer/Tk2d Porter/Convert tk2d → uGUI/Force Sprite Renderer (Selection)
```

Right-click a `tk2dSprite`/`tk2dSlicedSprite`/`tk2dClippedSprite`/`tk2dTiledSprite` component in the
Inspector for a per-component "Convert to Image" context menu entry, too.

For buttons using tk2d's `Animation`-transition pattern, create an `AnimatorController` somewhere in
your project with "Button" in its name (e.g. `Button.controller`) beforehand — the converter finds
and assigns it automatically.

### 2. Migrate referencing script fields

```
Tools/Wagenheimer/Tk2d Porter/Migrate tk2d Script Fields → uGUI (Dry Run Report)
Tools/Wagenheimer/Tk2d Porter/Migrate tk2d Script Fields → uGUI (Apply)
```

Run the Dry Run first, review the generated Markdown report (field rewrites + manual-review items),
then run Apply once you're comfortable with what it's about to change.

**Recommended order:** convert scene/prefab content first, THEN run the script field migrator, THEN
reopen each affected scene/prefab and re-drag any broken Inspector references (see Known Limitations
below) before committing.

---

## Known Limitations

- **Changing a field's C# type does not remap the serialized Inspector reference.** After the
  migrator rewrites `public tk2dUIItem btOk;` to `public Button btOk;`, any scene/prefab that already
  had that field assigned will show it as `Missing`/`None` after recompilation — the underlying
  `tk2dUIItem` component instance the reference pointed to was already destroyed by the scene
  converter. You must manually re-drag the correct component back into the field, per affected
  scene/prefab. There is no way around this — Unity does not remap serialized references across a
  field's declared-type change.
- The script field migrator uses line-based regex matching, not a real C# parser — multi-line field
  declarations and generic/nested tk2d field types (`List<tk2dSprite>`) are not detected.
- `Image` vs `SpriteRenderer` resolution for ambiguous `tk2dSprite*`-typed fields only searches
  **prefabs** (not scenes, to avoid disruptively opening/closing scenes during a batch scan) —
  unresolved fields default to `Image` and should be double-checked against the dry-run report.
- No 1:1 mapping is attempted for `tk2dUIToggleButtonGroup`, `tk2dSpriteAnimator`, or custom
  drag-and-drop control classes (`tk2dUIDragItemGrid`/`tk2dUIDragItemClamp`-style components) — these
  require a bespoke rewrite per project. They are flagged in the log (and the animator is disabled so
  it does not throw at runtime), never auto-converted.
- `tk2dClippedSprite` maps to `Image.Filled` on a single axis. A clip rect that also trims the
  opposite edge (or keeps the upper/right part) cannot be represented exactly and is reported for
  manual review.
- `tk2dRadialSprite` is not part of the official tk2d package; when present it is detected by type
  name and mapped to `Image.Filled/Radial360` through reflection. Verify the fill origin/direction.
- Converting a **prefab instance in a scene** changes that instance only. The tool unpacks it so the
  conversion can happen; open the prefab asset in Prefab Mode to change the prefab itself.
- The UI canvas is only created when the converted hierarchy is not already under a Canvas. If the
  project's own Canvas uses a different scaling convention, keep using it and verify the layout.

---

## License

MIT — see [LICENSE](LICENSE).

---

### Wagenheimer Unity ecosystem

[Package Hub](https://github.com/wagenheimer/UnityPackageHub) ·
[Unity Utils](https://github.com/wagenheimer/UnityUtils) ·
[Build Pipeline](https://github.com/wagenheimer/UnityBuildPipeline) ·
[Cloud Save](https://github.com/wagenheimer/UnityCloudSave) ·
[Rate Control](https://github.com/wagenheimer/UnityRateControl) ·
[IAP Helper](https://github.com/wagenheimer/UnityIAPHelper) ·
[LevelPlay Helper](https://github.com/wagenheimer/UnityLevelPlayHelper) ·
[Native Social](https://github.com/wagenheimer/UnityNativeSocial) ·
[Rewired Helper](https://github.com/wagenheimer/RewiredHelper) ·
[Timeline Typewriter](https://github.com/wagenheimer/UnityTimelineTypewriter) ·
[Tk2d Porter](https://github.com/wagenheimer/UnityTk2dPorter) ·
[Tracking](https://github.com/wagenheimer/UnityTracking) ·
[I2 Localization](https://github.com/wagenheimer/UnityI2Localization)

Explore every project at **[wagenheimer.com/opensource](https://wagenheimer.com/opensource)**.
