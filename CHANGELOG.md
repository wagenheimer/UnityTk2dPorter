# Changelog

All notable changes to this project will be documented in this file.

## [0.8.15] - 2026-12-15

### Fixed
- detect tk2dUIHoverDisabledItem by reflection to compile without the game-local class

## [0.8.14] - 2026-12-12

### Changed
- docs: point Buy Me a Coffee link to profile

## [0.8.13] - 2026-12-12

### Changed
- docs: add Buy Me a Coffee link

## [0.8.12] - 2026-11-28

### Changed
- chore: re-slot menu under Tools/Wagenheimer

## [Unreleased]

### Changed
- menu: the package's items now sit on a fixed alphabetical slot under **Tools ▸ Wagenheimer** (Package Hub first, Check for Updates last); internal order unchanged

## [0.8.11] - 2026-11-15

### Changed
- revert(package): remove the tools asmdef

## [0.8.10] - 2026-11-15

### Fixed
- add the missing meta for the tools asmdef

## [0.8.9] - 2026-11-15

### Fixed
- compile the editor tools into their own assembly

## [0.8.8] - 2026-11-15

### Fixed
- keep icon buttons from having their sprite replaced by the button frame

## [0.8.7] - 2026-11-15

### Fixed
- map clipped/radial/sliced sprites and tk2d UI collider fields

## [0.8.6] - 2026-11-15

### Fixed
- keep UI pixels-per-unit and snapshot TextMeshPro fields

## [0.8.5] - 2026-11-14

### Fixed
- index sprites by tk2d name, not sprite asset name

## [0.8.4] - 2026-11-14

### Added
- ship sprite/animation runtime, settings and automation API
- add a project inventory and an agent migration runbook
- remap script references across a tk2d conversion

### Fixed
- skip vendor scenes when scanning tk2d usage
- ignore vendor demo content and count component instances
- make the converters reusable across projects and Unity versions

### Changed
- chore: add Unity meta files for the audit and runbook

## [0.8.3] - 2026-11-12

### Changed
- chore: ignore Git Bash crash dumps (*.stackdump)

## [0.8.2] - 2026-10-31

### Fixed
- replace obsolete enableWordWrapping with textWrappingMode for TMP

### Changed
- chore: add issue and pull request templates [skip ci]
- chore: add issue/PR templates and ecosystem footer [skip ci]

## [0.8.1] - 2026-10-29

### Changed
- chore(deps): use the unpinned Package Hub git URL
- chore(deps): bump PackageHub dependency to v1.0.5
- chore: update UnityPackageHub dependency to v1.0.1

## [0.8.0] - 2026-09-18

## [0.7.5] - 2026-09-18

### Changed
- **Centralized Update Management**: Replaced standalone update checker with dependency on `com.wagenheimer.packagehub` (`UnityPackageHub`). Updates, changelogs, and package management are now handled centrally through the unified Wagenheimer Package Hub.

## [0.7.4] - 2026-07-20

## [0.7.3] - 2026-07-20

### Fixed
- Prevent `SerializedObject target has been destroyed` in `TextMeshProToUGUIConverter` by unselecting target and calling `GUIUtility.ExitGUI()` after conversion.
- Prevent `MissingReferenceException` in `SpriteRendererToImageConverter` by caching GameObject reference before destroying the `SpriteRenderer` component.
## [0.7.2] - 2026-07-20

### Fixed
- Unpack prefab instance root completely before reparenting under Canvas or converting Transform to RectTransform/Image, resolving Unity Editor errors when converting objects within prefab instances.
## [0.7.1] - 2026-07-20

### Fixed
- Add missing `SpriteRendererToImageConverter.cs.meta` file required for Unity Package Manager (UPM) to recognize and compile the converter script.

## [0.7.0] - 2026-07-20

## [0.6.0] - 2026-07-20

### Added
- `SpriteRendererToImageConverter`: convert native Unity `SpriteRenderer` components directly to uGUI `Image` components via Context Menu (`CONTEXT/SpriteRenderer/Convert to Image (uGUI)`) and menu item (`Tools/Wagenheimer/Tk2d Porter/Convert SpriteRenderer → Image (Selection)`).

## [0.5.2] - 2026-07-20

## [0.5.1] - 2026-07-20

### Fixed
- Inherit `TextMeshProToUGUIConverter` from `TMP_EditorPanel` instead of `Editor` to preserve TextMeshPro's native rich inspector UI while keeping the conversion button.

## [0.5.0] - 2026-07-17

### Added
- simplify conversion menus into root of Tools/Wagenheimer/Tk2d Porter/ and add CONTEXT menu support for converting individual components to SpriteRenderer

## [0.4.4] - 2026-07-17

### Fixed
- resolve NRE when converting tk2d to SpriteRenderer by destroying legacy Mesh components before adding SpriteRenderer

## [0.4.3] - 2026-07-12

### Fixed
- stop touching already-correct sprites; stop reparenting/destroying GameObjects during scrollbar conversion (was corrupting hierarchy and zeroing Transform scale via nested prefab unpack interaction)

## [0.4.2] - 2026-07-12

### Fixed
- use TextureImporterSettings for spriteAlignment (not exposed directly on TextureImporter)

## [0.4.1] - 2026-07-12

### Fixed
- only use Multiple sprite import mode for shared atlas regions, Single otherwise

## [0.4.0] - 2026-07-12

### Added
- convert tk2dUIScrollbar roots without their own sprite (background/handle/fill wiring, SendMessage relay, dead wrapper cleanup)

## [0.3.0] - 2026-07-12

### Added
- Toggle uses SpriteSwap for hover feedback, fully cleans up nested checkbox wrapper hierarchy

## [0.2.3] - 2026-07-12

### Fixed
- remove leftover MeshRenderer/MeshFilter after TextMeshPro to TextMeshProUGUI conversion

## [0.2.2] - 2026-07-12

### Fixed
- consolidate all menu items under Tools/Wagenheimer/Tk2d Porter

## [0.2.1] - 2026-07-12

### Fixed
- add missing .meta files (Unity ignores immutable package folders without them)

## [0.2.0] - 2026-07-12

### Added
- initial release of Tk2d Porter

## [0.1.0] - 2026-07-11

### Added
- Initial release: `Tk2dImageConverter` (tk2d sprites/buttons/toggles/scrollbars → uGUI Image/Button/Toggle/Slider), `Tk2dSpriteRendererConverter` (tk2d sprites → native `SpriteRenderer` for world-space/gameplay use), `Tk2dConversionRouter` (auto-detect which of the two to use based on whether the object sits under a `Canvas`), `TextMeshProToUGUIConverter` (per-component Inspector button), `Tk2dScriptFieldMigrator` (mechanical C# field-declaration migration with a dry-run report), `UIEventRelay` (preserves tk2d's `SendMessage`-based click/toggle wiring on the new UGUI components), and an auto-updater (`UpdateChecker`/`UpdateAvailableWindow`).
