using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.Events;
using System.Text;
using System.Collections.Generic;
using TMPro;

/// <summary>
/// Converts tk2d sprites/buttons/toggles/scrollbars/TextMeshPro to their uGUI
/// equivalents (Image/Button/Toggle/Slider/TextMeshProUGUI). For world-space
/// gameplay sprites use Tk2dSpriteRendererConverter instead — see
/// Tk2dConversionRouter for an auto-detecting menu that picks the right one.
/// </summary>
public static class Tk2dImageConverter
{
    // Avoids showing the "AnimatorController not found" dialog more than once
    // per conversion batch (several buttons in the same selection).
    private static bool _missingButtonControllerWarned = false;

    // tk2dUIHoverDisabledItem is a game-local helper in some tk2d projects, not part of the
    // 2D Toolkit asset, so never reference its type at compile time. Look it up by type name
    // and read its public state fields through reflection.
    private static Component FindHoverDisabledItem(GameObject go, bool includeChildren)
    {
        if (go == null) return null;
        var components = includeChildren ? go.GetComponentsInChildren<Component>(true) : go.GetComponents<Component>();
        foreach (var comp in components)
        {
            if (comp != null && comp.GetType().Name == "tk2dUIHoverDisabledItem")
                return comp;
        }
        return null;
    }

    private static GameObject HoverState(Component hoverItem, string fieldName)
    {
        if (hoverItem == null) return null;
        var field = hoverItem.GetType().GetField(fieldName);
        return field != null ? field.GetValue(hoverItem) as GameObject : null;
    }

    // Canvases created during the current batch, refreshed once at the end so
    // the CanvasScaler applies immediately (otherwise the new canvas keeps the
    // stale screen rect until the next editor update and the converted layout
    // looks misplaced until Play).
    private static readonly List<Canvas> CreatedCanvases = new List<Canvas>();

    // Canvas reused for every root in the same batch: selecting several HUD
    // roots must not create several overlapping overlay canvases.
    private static Canvas _batchCanvas;

    [MenuItem("Tools/Wagenheimer/Tk2d Porter/Force Convert to uGUI Image (Selection)", false, 30)]
    private static void ConvertFromMenuItem()
    {
        var selected = Selection.gameObjects;
        if (selected.Length == 0) return;

        int count = 0;
        StringBuilder log = new StringBuilder();
        var converted = new List<GameObject>();

        // Avoids the Inspector trying to redraw a component (TextMeshPro,
        // tk2dUIScrollbar, etc.) at the exact moment it's destroyed in the loop.
        Selection.activeObject = null;

        _missingButtonControllerWarned = false;
        BeginCanvasBatch();

        Undo.SetCurrentGroupName("Convert tk2d to uGUI Image");
        int group = Undo.GetCurrentGroup();

        Debug.Log($"[Tk2dConverter] Starting conversion of {selected.Length} selected object(s)...");

        // One reimport per atlas instead of one per sprite (see Prewarm).
        var prewarmSprites = new List<tk2dBaseSprite>();
        foreach (var go in selected)
            prewarmSprites.AddRange(go.GetComponentsInChildren<tk2dBaseSprite>(true));
        Tk2dSpriteAssetUtility.Prewarm(prewarmSprites, 0f, 100f);

        foreach (var go in selected)
        {
            EnsureCanvasParent(go);
            ConvertRecursive(go, converted, log, ref count);
            PurgeOrphanedTk2dUIComponents(go);
        }

        Undo.CollapseUndoOperations(group);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        RefreshCreatedCanvases();

        Debug.Log($"[Tk2dConverter] Conversion finished. {count} sprite(s) converted.");

        if (count > 0)
        {
            Debug.Log($"Converted {count} tk2d sprite(s) to Image:\n{log}");

            var allConverted = new List<GameObject>();
            foreach (var go in selected)
            {
                var sprites = go.GetComponentsInChildren<tk2dBaseSprite>(true);
                foreach (var spr in sprites)
                {
                    if (spr != null && spr.gameObject != null && spr.GetComponent<Image>() != null)
                    {
                        if (!allConverted.Contains(spr.gameObject))
                            allConverted.Add(spr.gameObject);
                    }
                }
            }

            if (allConverted.Count > 0)
                Selection.objects = allConverted.ToArray();
        }
    }

    [MenuItem("Tools/Wagenheimer/Tk2d Porter/Force Convert to uGUI Image (Selection)", true)]
    private static bool ValidateConvertFromMenuItem()
    {
        var go = Selection.activeGameObject;
        return go != null && go.GetComponentInChildren<tk2dBaseSprite>(true) != null;
    }

    [MenuItem("CONTEXT/tk2dSprite/Convert to Image", false, 1000)]
    private static void ConvertSpriteFromContext(MenuCommand command)
    {
        ConvertContext(command);
    }

    [MenuItem("CONTEXT/tk2dSlicedSprite/Convert to Image", false, 1000)]
    private static void ConvertSlicedFromContext(MenuCommand command)
    {
        ConvertContext(command);
    }

    [MenuItem("CONTEXT/tk2dClippedSprite/Convert to Image", false, 1000)]
    private static void ConvertClippedFromContext(MenuCommand command)
    {
        ConvertContext(command);
    }

    [MenuItem("CONTEXT/tk2dTiledSprite/Convert to Image", false, 1000)]
    private static void ConvertTiledFromContext(MenuCommand command)
    {
        ConvertContext(command);
    }

    private static void ConvertContext(MenuCommand command)
    {
        if (command.context is tk2dBaseSprite spr)
        {
            Selection.activeObject = null;
            _missingButtonControllerWarned = false;
            BeginCanvasBatch();

            Undo.SetCurrentGroupName("Convert tk2d to uGUI Image");
            int group = Undo.GetCurrentGroup();

            EnsureCanvasParent(spr.gameObject);

            var converted = new List<GameObject>();
            var log = new StringBuilder();
            int count = 0;
            ConvertRecursive(spr.gameObject, converted, log, ref count);
            PurgeOrphanedTk2dUIComponents(spr.gameObject);

            Undo.CollapseUndoOperations(group);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            RefreshCreatedCanvases();

            if (count > 0)
                Debug.Log($"Converted {count} tk2d sprite(s) to Image:\n{log}");
        }
    }

    /// <summary>
    /// Removes orphaned tk2dUI* components that didn't belong to any
    /// converted sprite/button/toggle (e.g. a tk2dUIToggleButtonGroup
    /// coordinator on the parent panel, now useless and holding broken
    /// references to already-destroyed components).
    /// </summary>
    internal static void PurgeOrphanedTk2dUIComponents(GameObject root)
    {
        var all = root.GetComponentsInChildren<Component>(true);
        int removed = 0;

        foreach (var comp in all)
        {
            if (comp == null) continue;

            string typeName = comp.GetType().Name;
            if (!typeName.StartsWith("tk2dUI")) continue;

            if (!IsRemovableTk2dUIComponent(comp))
            {
                Debug.Log($"[Tk2dConverter]   Preserving '{typeName}' on '{comp.gameObject.name}' — it is not a tk2d-owned visual component (custom project script or shared tk2d service).", comp.gameObject);
                continue;
            }

            try
            {
                Debug.LogWarning($"[Tk2dConverter]   Removing orphaned tk2dUI component '{typeName}' on '{comp.gameObject.name}'.", comp.gameObject);
                Undo.DestroyObjectImmediate(comp);
                removed++;
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter]   ✗ Failed to remove orphaned '{typeName}' on '{comp.gameObject.name}': {ex.Message}", comp.gameObject);
            }
        }

        if (removed > 0)
            Debug.Log($"[Tk2dConverter] '{root.name}': {removed} orphaned tk2dUI component(s) removed in final cleanup.");

        // tk2dCameraAnchor rewrites transform.position every frame to stay
        // pinned to the camera. On a RectTransform inside a screen-space canvas
        // that puts the element at a screen-space world position and breaks the
        // layout, so it must not survive the conversion.
        foreach (var anchor in root.GetComponentsInChildren<tk2dCameraAnchor>(true))
        {
            if (anchor == null) continue;
            Debug.Log($"[Tk2dConverter]   Removing '{anchor.GetType().Name}' on '{anchor.gameObject.name}' — the Canvas now handles the anchoring.", anchor.gameObject);
            Undo.DestroyObjectImmediate(anchor);
        }
    }

    internal static void ConvertRecursive(GameObject root, List<GameObject> converted, StringBuilder log, ref int count)
    {
        var sprites = root.GetComponentsInChildren<tk2dBaseSprite>(true);
        Debug.Log($"[Tk2dConverter] '{root.name}': {sprites.Length} tk2d sprite(s) found in the hierarchy.");

        foreach (var spr in sprites)
        {
            if (spr == null) continue;
            if (spr.gameObject.GetComponent<Image>() != null) continue;

            var go = spr.gameObject;
            var sprName = go.name;
            var sprType = spr.GetType().Name;

            Debug.Log($"[Tk2dConverter] Converting '{sprName}' ({sprType})...");

            try
            {
                if (Convert(spr))
                {
                    converted.Add(go);
                    log.AppendLine($"  • {sprName} ({sprType})");
                    count++;
                    Debug.Log($"[Tk2dConverter] ✓ '{sprName}' converted successfully.");
                }
                else
                {
                    Debug.LogWarning($"[Tk2dConverter] ✗ '{sprName}' was not converted (Convert returned false).");
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter] ✗ Exception converting '{sprName}': {ex}", go);
            }
        }

        // Second pass: tk2d scrollbars, whose root GameObject typically has
        // no sprite of its own either — the background/handle/fill sprites
        // live on separate children (barUIItem/thumbBtn/highlightProgressBar).
        // Runs BEFORE the button pass so the scrollbar's own tk2dUIItem-based
        // children (background track, drag handle) get their tk2dUIItem
        // stripped here instead of being (harmlessly but noisily) mistaken
        // for stray buttons by the pass below.
        ConvertScrollbarRootsRecursive(root, converted, log, ref count);

        // Third pass: tk2d buttons whose visual doesn't live on the
        // GameObject itself, but on state children (Off/On/Disabled via
        // tk2dUIHoverDisabledItem). Those GameObjects have no
        // tk2dBaseSprite of their own, so the loop above never touches
        // them — without this, tk2dUIItem/tk2dUITweenItem/etc. would be left
        // orphaned.
        ConvertButtonRootsRecursive(root, converted, log, ref count);

        // Fourth pass: tk2d toggles (same Off/On state-children pattern, but
        // via tk2dUIToggleButton/tk2dUIToggleControl).
        ConvertToggleRootsRecursive(root, converted, log, ref count);
    }

    private static void ConvertScrollbarRootsRecursive(GameObject root, List<GameObject> converted, StringBuilder log, ref int count)
    {
        var scrollbars = root.GetComponentsInChildren<tk2dUIScrollbar>(true);
        Debug.Log($"[Tk2dConverter] '{root.name}': {scrollbars.Length} tk2dUIScrollbar found in the hierarchy.");

        foreach (var sb in scrollbars)
        {
            if (sb == null) continue;
            var go = sb.gameObject;

            if (go.GetComponent<Slider>() != null) continue; // already converted
            if (go.GetComponent<tk2dBaseSprite>() != null) continue; // handled by the sprite loop's ConvertLegacyComponents call

            Debug.Log($"[Tk2dConverter] Converting scrollbar (no sprite of its own) '{go.name}'...");

            try
            {
                Tk2dSpriteAssetUtility.UnpackIfPrefabInstance(go);

                EnsureRectTransform(go);
                Undo.RegisterCompleteObjectUndo(go, "Convert tk2d Scrollbar Root");

                ConfigureScrollbar(go, sb);
                RemoveLegacyTk2dUIComponents(go);
                Tk2dSpriteAssetUtility.RemoveLegacyComponents(go);

                EditorUtility.SetDirty(go);

                converted.Add(go);
                log.AppendLine($"  • {go.name} (Scrollbar Root)");
                count++;
                Debug.Log($"[Tk2dConverter] ✓ '{go.name}' (scrollbar) converted successfully.");
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter] ✗ Exception converting scrollbar '{go.name}': {ex}", go);
            }
        }
    }

    private static void ConvertButtonRootsRecursive(GameObject root, List<GameObject> converted, StringBuilder log, ref int count)
    {
        var uiItems = root.GetComponentsInChildren<tk2dUIItem>(true);
        Debug.Log($"[Tk2dConverter] '{root.name}': {uiItems.Length} tk2dUIItem (button) found in the hierarchy.");

        foreach (var item in uiItems)
        {
            if (item == null) continue;
            var go = item.gameObject;

            if (go.GetComponent<Button>() != null) continue; // already converted (had its own sprite)
            if (go.GetComponent<tk2dBaseSprite>() != null) continue; // will be/was handled by the sprite loop
            if (go.GetComponent<tk2dUIToggleButton>() != null) continue; // it's a toggle, handled separately

            Debug.Log($"[Tk2dConverter] Converting button (no sprite of its own) '{go.name}'...");

            try
            {
                if (ConvertButtonRoot(go))
                {
                    converted.Add(go);
                    log.AppendLine($"  • {go.name} (Button Root)");
                    count++;
                    Debug.Log($"[Tk2dConverter] ✓ '{go.name}' (button) converted successfully.");
                }
                else
                {
                    Debug.LogWarning($"[Tk2dConverter] ✗ '{go.name}' (button) could not be converted automatically. " +
                                     "No already-converted (Image) visual state (Off/On) was found — convert it manually.", go);
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter] ✗ Exception converting button '{go.name}': {ex}", go);
            }
        }
    }

    /// <summary>
    /// Converts the root of a tk2d button whose visual lives in state
    /// children (Off/On/Disabled) instead of a tk2dBaseSprite of its own.
    /// Extracts the already-converted Image from the normal state, applies it
    /// to the root, and discards the state children.
    /// </summary>
    internal static bool ConvertButtonRoot(GameObject go)
    {
        if (go == null) return false;

        var hoverItem = FindHoverDisabledItem(go, false);

        GameObject outGO = HoverState(hoverItem, "outStateGO");
        GameObject overGO = HoverState(hoverItem, "overStateGO");
        GameObject disabledGO = HoverState(hoverItem, "disabledStateGO");

        GameObject normalStateGO = outGO != null ? outGO : FindChildByName(go, "Off", "Normal", "Idle");
        if (normalStateGO == null)
            normalStateGO = overGO != null ? overGO : FindChildByName(go, "On", "Over", "Highlighted");

        Image sourceImage = normalStateGO != null ? normalStateGO.GetComponent<Image>() : null;

        if (sourceImage == null)
        {
            return false;
        }

        Tk2dSpriteAssetUtility.UnpackIfPrefabInstance(go);

        EnsureRectTransform(go);
        Undo.RegisterCompleteObjectUndo(go, "Convert tk2d Button Root");

        var sourceRect = sourceImage.GetComponent<RectTransform>();
        Vector2 size = sourceRect != null ? sourceRect.sizeDelta : Vector2.zero;

        var boxCollider = go.GetComponent<BoxCollider>();
        if (size == Vector2.zero && boxCollider != null)
        {
            size = new Vector2(boxCollider.size.x, boxCollider.size.y);
        }

        var image = Undo.AddComponent<Image>(go);
        image.sprite = sourceImage.sprite;
        image.color = sourceImage.color;
        image.type = sourceImage.type;
        image.fillCenter = sourceImage.fillCenter;
        image.raycastTarget = true;

        var rt = go.GetComponent<RectTransform>();
        if (size != Vector2.zero)
            rt.sizeDelta = size;

        // The state children (Off/On/Disabled) already had their visual
        // merged into the root Image — they're no longer needed. "Label"
        // and any other child that isn't part of the state trio is preserved.
        if (outGO != null && outGO != go) Undo.DestroyObjectImmediate(outGO);
        if (overGO != null && overGO != go && overGO != outGO) Undo.DestroyObjectImmediate(overGO);
        if (disabledGO != null && disabledGO != go && disabledGO != outGO && disabledGO != overGO) Undo.DestroyObjectImmediate(disabledGO);

        ConvertLegacyComponents(go);

        EditorUtility.SetDirty(go);
        return true;
    }

    private static GameObject FindChildByName(GameObject parent, params string[] names)
    {
        foreach (Transform child in parent.transform)
        {
            foreach (var name in names)
            {
                if (child.name.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                    return child.gameObject;
            }
        }
        return null;
    }

    private static void ConvertToggleRootsRecursive(GameObject root, List<GameObject> converted, StringBuilder log, ref int count)
    {
        var toggles = root.GetComponentsInChildren<tk2dUIToggleButton>(true);
        Debug.Log($"[Tk2dConverter] '{root.name}': {toggles.Length} tk2dUIToggleButton (toggle) found in the hierarchy.");

        foreach (var t in toggles)
        {
            if (t == null) continue;
            var go = t.gameObject;

            if (go.GetComponent<Toggle>() != null) continue; // already converted
            if (go.GetComponent<tk2dBaseSprite>() != null) continue; // handled by the sprite loop

            Debug.Log($"[Tk2dConverter] Converting toggle (no sprite of its own) '{go.name}'...");

            try
            {
                if (ConvertToggleRoot(go))
                {
                    converted.Add(go);
                    log.AppendLine($"  • {go.name} (Toggle Root)");
                    count++;
                    Debug.Log($"[Tk2dConverter] ✓ '{go.name}' (toggle) converted successfully.");
                }
                else
                {
                    Debug.LogWarning($"[Tk2dConverter] ✗ '{go.name}' (toggle) could not be converted automatically. " +
                                     "No already-converted (Image) visual state (Off/On) was found — convert it manually.", go);
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter] ✗ Exception converting toggle '{go.name}': {ex}", go);
            }
        }
    }

    /// <summary>
    /// Converts the root of a tk2d toggle whose visual lives in state
    /// children (Off/On, plus an optional nested hover component for
    /// Over/Out highlight sprites — the common "CheckBox/Graphics/
    /// BackgroundOver,BackgroundOut,Check" tk2d checkbox pattern) instead of
    /// a tk2dBaseSprite of its own. "Off"/"Out" becomes the background Image
    /// (Toggle.targetGraphic); "Over" (if any) becomes the SpriteSwap
    /// highlighted sprite; "On"/"Check" is pulled out as a direct child and
    /// becomes the checkmark (Toggle.graphic). Every leftover wrapper
    /// GameObject (CheckBox, Graphics, the old Off/Over state objects) is
    /// destroyed — nothing but the Toggle root + checkmark child remains.
    /// </summary>
    internal static bool ConvertToggleRoot(GameObject go)
    {
        if (go == null) return false;

        var toggleComp = go.GetComponent<tk2dUIToggleButton>();
        if (toggleComp == null) return false;

        GameObject offGO = toggleComp.offStateGO;
        GameObject onGO = toggleComp.onStateGO;

        // Some tk2d checkboxes also drive a separate hover highlight
        // (Over/Out), independent of the on/off state, via a nested
        // tk2dUIHoverDisabledItem — reuse it for the Toggle's SpriteSwap
        // "Highlighted" sprite.
        var hoverItem = FindHoverDisabledItem(go, true);
        GameObject hoverOutGO = HoverState(hoverItem, "outStateGO");
        GameObject hoverOverGO = HoverState(hoverItem, "overStateGO");

        Image backgroundSource = (hoverOutGO != null ? hoverOutGO.GetComponent<Image>() : null)
            ?? (offGO != null ? offGO.GetComponent<Image>() : null)
            ?? (onGO != null ? onGO.GetComponent<Image>() : null);

        if (backgroundSource == null)
        {
            return false;
        }

        Sprite highlightedSprite = hoverOverGO != null ? hoverOverGO.GetComponent<Image>()?.sprite : null;

        Tk2dSpriteAssetUtility.UnpackIfPrefabInstance(go);

        EnsureRectTransform(go);
        Undo.RegisterCompleteObjectUndo(go, "Convert tk2d Toggle Root");

        var sourceRect = backgroundSource.GetComponent<RectTransform>();
        Vector2 size = sourceRect != null ? sourceRect.sizeDelta : Vector2.zero;

        var boxCollider = go.GetComponent<BoxCollider>();
        if (size == Vector2.zero && boxCollider != null)
        {
            size = new Vector2(boxCollider.size.x, boxCollider.size.y);
        }

        var image = Undo.AddComponent<Image>(go);
        image.sprite = backgroundSource.sprite;
        image.color = backgroundSource.color;
        image.type = backgroundSource.type;
        image.fillCenter = backgroundSource.fillCenter;
        image.raycastTarget = true;

        var rt = go.GetComponent<RectTransform>();
        if (size != Vector2.zero)
            rt.sizeDelta = size;

        // Pull the checkmark ("On") out of whatever wrapper hierarchy it was
        // nested in (CheckBox/Graphics/...) so it survives as a direct
        // child, then wipe every other leftover state/wrapper GameObject —
        // but never anything outside that subtree (e.g. a sibling text
        // label like "labelFullScreen" is left untouched).
        if (onGO != null && onGO.transform.parent != go.transform)
            Undo.SetTransformParent(onGO.transform, go.transform, "Reparent checkmark");

        DestroyStateWrapperAncestor(go, offGO, onGO);
        DestroyStateWrapperAncestor(go, hoverOutGO, onGO);
        DestroyStateWrapperAncestor(go, hoverOverGO, onGO);

        ConvertLegacyComponents(go);
        ApplyToggleSpriteSwap(go, highlightedSprite);

        EditorUtility.SetDirty(go);
        return true;
    }

    /// <summary>
    /// Destroys the direct child of <paramref name="root"/> that is (or
    /// contains) <paramref name="descendant"/>, unless that's the same
    /// object as <paramref name="keep"/> or an ancestor of it — used to wipe
    /// an entire now-useless wrapper hierarchy (e.g. "CheckBox/Graphics") in
    /// one shot instead of destroying only the specific leaf that supplied a
    /// sprite.
    /// </summary>
    private static void DestroyStateWrapperAncestor(GameObject root, GameObject descendant, GameObject keep)
    {
        if (descendant == null || descendant == root) return;

        var t = descendant.transform;
        while (t != null && t.parent != root.transform)
            t = t.parent;

        if (t == null || t == root.transform) return;

        var topLevelChild = t.gameObject;
        if (topLevelChild == keep) return;
        if (keep != null && keep.transform.IsChildOf(t)) return;

        if (topLevelChild != null)
            Undo.DestroyObjectImmediate(topLevelChild);
    }

    /// <summary>
    /// Sets up SpriteSwap as the Toggle's interaction-feedback transition
    /// (hover highlight), independent of the on/off checkmark graphic.
    /// </summary>
    private static void ApplyToggleSpriteSwap(GameObject go, Sprite highlightedSprite)
    {
        if (highlightedSprite == null) return;

        var toggle = go.GetComponent<Toggle>();
        if (toggle == null) return;

        toggle.transition = Selectable.Transition.SpriteSwap;
        var spriteState = toggle.spriteState;
        spriteState.highlightedSprite = highlightedSprite;
        toggle.spriteState = spriteState;
    }

    internal static bool Convert(tk2dBaseSprite spr)
    {
        if (spr == null) return false;

        GameObject go = spr.gameObject;

        Tk2dSpriteAssetUtility.UnpackIfPrefabInstance(go);

        EnsureRectTransform(go);

        Undo.RegisterCompleteObjectUndo(go, "Convert tk2d to Image");

        var def = spr.CurrentSprite;
        if (def == null)
        {
            Debug.LogWarning($"'{go.name}' has no CurrentSprite definition.", go);
            return false;
        }

        System.Type spriteType = spr.GetType();

        Color color = spr.color;
        bool flipX = spr.FlipX;
        bool flipY = spr.FlipY;
        int sortingOrder = spr.SortingOrder;

        Vector2 slicedBorderBL = Vector2.zero;
        Vector2 slicedBorderTR = Vector2.zero;
        if (spr is tk2dSlicedSprite sliced)
        {
            slicedBorderBL = new Vector2(sliced.borderLeft, sliced.borderBottom);
            slicedBorderTR = new Vector2(sliced.borderRight, sliced.borderTop);
        }

        Vector2 clipBL = Vector2.zero;
        Vector2 clipTR = Vector2.one;
        if (spr is tk2dClippedSprite clipped)
        {
            clipBL = clipped.clipBottomLeft;
            clipTR = clipped.clipTopRight;
        }

        bool isSliced = spriteType == typeof(tk2dSlicedSprite);

        Sprite unitySprite = Tk2dSpriteAssetUtility.FindOrCreateSpriteAsset(spr, def, isSliced, slicedBorderBL, slicedBorderTR, 0f, 100f);
        if (unitySprite == null)
        {
            Debug.LogWarning($"'{go.name}': Could not find/create Sprite asset for '{def.name}'. Creating Image with null sprite.", go);
        }

        Vector2 targetSize = Tk2dSpriteAssetUtility.CalculateTargetSize(spr, def, unitySprite);

        Tk2dSpriteAssetUtility.DestroyTk2dSpriteComponents(go, spr);

        RectTransform rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = targetSize;

        var image = go.AddComponent<Image>();
        image.sprite = unitySprite;
        image.color = color;
        image.raycastTarget = true;

        if (flipX || flipY)
        {
            Vector3 localScale = rt.localScale;
            if (flipX) localScale.x *= -1;
            if (flipY) localScale.y *= -1;
            rt.localScale = localScale;
        }

        SetupCanvasSorting(go, sortingOrder);

        if (spriteType == typeof(tk2dSlicedSprite))
        {
            image.type = Image.Type.Sliced;
            image.fillCenter = true;
            ApplySpritePixelUnitMultiplier(image);
        }
        else if (spriteType == typeof(tk2dClippedSprite))
        {
            ConfigureClippedImage(image, go, clipBL, clipTR);
        }
        else if (spriteType == typeof(tk2dTiledSprite))
        {
            image.type = Image.Type.Tiled;
            ApplySpritePixelUnitMultiplier(image);
        }
        else if (spriteType.Name == "tk2dRadialSprite")
        {
            ConfigureRadialImage(image, spr, go);
        }
        else
        {
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
        }

        Tk2dSpriteAssetUtility.DisableUnsupportedAnimator(go);

        Debug.Log($"[Tk2dConverter]   '{go.name}': Image created, starting legacy component conversion...");
        ConvertLegacyComponents(go);

        if (spriteType != typeof(tk2dSprite))
        {
            Debug.Log($"'{go.name}': Converted {spriteType.Name} to Image ({image.type}). Check result manually.", go);
        }

        EditorUtility.SetDirty(go);
        return true;
    }

    /// <summary>
    /// uGUI's Image scales 9-slice borders (and tiled repeats) by
    /// sprite.pixelsPerUnit / (canvas.referencePixelsPerUnit *
    /// pixelsPerUnitMultiplier). tk2d works in "1 texel = 1 unit", so when the
    /// canvas uses a different Reference Pixels Per Unit (e.g. 100) the borders
    /// would come out 100x too small. Setting the multiplier keeps 1 texel ==
    /// 1 canvas unit, matching what tk2d drew, without touching the texture's
    /// import settings (which may be shared by other systems).
    /// </summary>
    private static void ApplySpritePixelUnitMultiplier(Image image)
    {
        if (image == null || image.sprite == null) return;

        var canvas = image.canvas;
        if (canvas == null || canvas.referencePixelsPerUnit <= 0f) return;

        float multiplier = image.sprite.pixelsPerUnit / canvas.referencePixelsPerUnit;
        if (multiplier <= 0f || Mathf.Approximately(multiplier, 1f)) return;

        image.pixelsPerUnitMultiplier = multiplier;
        Debug.Log($"[Tk2dConverter] '{image.name}': pixelsPerUnitMultiplier = {multiplier:0.####} " +
                  $"(sprite PPU {image.sprite.pixelsPerUnit}, canvas ref PPU {canvas.referencePixelsPerUnit}).", image);
    }

    /// <summary>
    /// tk2dClippedSprite exposes a normalised clip rect. uGUI's Filled image
    /// can only animate along one axis, so pick the axis that is actually
    /// clipped and use its extent as the fill amount (the previous code always
    /// used Horizontal and the clipped AREA, which is wrong for a vertical
    /// reveal and for a full-height horizontal one).
    /// </summary>
    private static void ConfigureClippedImage(Image image, GameObject go, Vector2 clipBL, Vector2 clipTR)
    {
        float width = Mathf.Clamp01(clipTR.x - clipBL.x);
        float height = Mathf.Clamp01(clipTR.y - clipBL.y);

        image.type = Image.Type.Filled;
        image.preserveAspect = false;

        if (height < 0.999f && width >= 0.999f)
        {
            image.fillMethod = Image.FillMethod.Vertical;
            image.fillOrigin = (int)Image.OriginVertical.Bottom;
            image.fillAmount = height;

            if (clipBL.y > 0.001f)
            {
                Debug.LogWarning($"'{go.name}': tk2dClippedSprite keeps the UPPER part of the sprite " +
                                 "(clipBottomLeft.y > 0). Image.Filled can only reveal from the bottom — " +
                                 "verify the reveal direction.", go);
            }
        }
        else
        {
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            image.fillAmount = width;

            if (clipBL.x > 0.001f)
            {
                Debug.LogWarning($"'{go.name}': tk2dClippedSprite keeps the RIGHT part of the sprite " +
                                 "(clipBottomLeft.x > 0). Image.Filled can only reveal from the left — " +
                                 "verify the reveal direction.", go);
            }

            if (height < 0.999f)
            {
                Debug.LogWarning($"'{go.name}': tk2dClippedSprite clips BOTH axes; only the horizontal " +
                                 "extent was mapped to Image.Filled. Review manually if the vertical clip matters.", go);
            }
        }
    }

    /// <summary>
    /// tk2dRadialSprite is a project-local component (it lives outside the
    /// tk2d package in this project), so it can't be referenced by type here —
    /// its VisibleAmount/RotationDirection are read through reflection and
    /// mapped to Image.Filled/Radial360.
    /// </summary>
    private static void ConfigureRadialImage(Image image, tk2dBaseSprite spr, GameObject go)
    {
        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Radial360;
        image.preserveAspect = true;

        float visibleAmount = 1f;
        bool clockwise = true;

        var type = spr.GetType();
        var visibleProp = type.GetProperty("VisibleAmount");
        if (visibleProp != null && visibleProp.PropertyType == typeof(float))
            visibleAmount = (float)visibleProp.GetValue(spr);

        var directionProp = type.GetProperty("RotationDirection");
        if (directionProp != null)
            clockwise = directionProp.GetValue(spr).ToString() != "CounterClockwise";

        image.fillOrigin = (int)Image.Origin360.Top;
        image.fillClockwise = clockwise;
        image.fillAmount = Mathf.Clamp01(visibleAmount);

        Debug.Log($"[Tk2dConverter] '{go.name}': tk2dRadialSprite → Image Filled/Radial360 " +
                  $"(fillAmount {image.fillAmount:0.##}, clockwise {clockwise}). Check the fill origin/direction manually.", go);
    }


    private static void ConvertLegacyComponents(GameObject go)
    {
        ConvertTextMeshProToUGUIRecursive(go);
        ConvertTk2dUIScrollbarToSlider(go);
        RemoveLegacyTk2dUIComponents(go);
        Tk2dSpriteAssetUtility.RemoveLegacyComponents(go);
    }

    private static void ConvertTextMeshProToUGUIRecursive(GameObject go)
    {
        var textMeshPros = go.GetComponents<TextMeshPro>();
        foreach (var tmp in textMeshPros)
        {
            if (tmp != null && go.GetComponent<TextMeshProUGUI>() == null)
            {
                ConvertTextMeshProToUGUI(go, tmp);
            }
        }

        foreach (Transform child in go.transform)
        {
            ConvertTextMeshProToUGUIRecursive(child.gameObject);
        }
    }

    private static void ConvertTextMeshProToUGUI(GameObject go, TextMeshPro textMeshPro)
    {
        if (textMeshPro == null) return;

        try
        {
            // Copy every serialized TMP field (margins, auto-size bounds,
            // spacing options, masking, ...) instead of a hand-picked subset, so
            // the converted label matches the 3D one exactly. The values below
            // are re-applied explicitly as a safety net: asset references and
            // text are the fields that matter most if a property name differs
            // between TextMeshPro and TextMeshProUGUI.
            string json = EditorJsonUtility.ToJson(textMeshPro);

            string text = textMeshPro.text;
            TMP_FontAsset font = textMeshPro.font;
            Material fontMaterial = textMeshPro.fontSharedMaterial;

            Undo.DestroyObjectImmediate(textMeshPro);

            var rt = go.GetComponent<RectTransform>();
            if (rt == null)
                rt = Undo.AddComponent<RectTransform>(go);

            var tmpUGUI = Undo.AddComponent<TextMeshProUGUI>(go);
            EditorJsonUtility.FromJsonOverwrite(json, tmpUGUI);

            tmpUGUI.text = text;
            tmpUGUI.font = font;
            tmpUGUI.fontSharedMaterial = fontMaterial;
            tmpUGUI.raycastTarget = true;

            // TextMeshProUGUI renders via CanvasRenderer, not a MeshRenderer —
            // the 3D TextMeshPro's MeshRenderer/MeshFilter are dead weight now.
            var meshRenderer = go.GetComponent<MeshRenderer>();
            if (meshRenderer != null) Undo.DestroyObjectImmediate(meshRenderer);

            var meshFilter = go.GetComponent<MeshFilter>();
            if (meshFilter != null) Undo.DestroyObjectImmediate(meshFilter);

            EditorUtility.SetDirty(go);
            Debug.Log($"✓ [{go.name}] TextMeshPro → TextMeshProUGUI", go);
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"✗ [{go.name}] TextMeshPro conversion failed: {ex.Message}", go);
        }
    }

    private static void ConvertTk2dUIScrollbarToSlider(GameObject go)
    {
        var scrollbar = go.GetComponent<tk2dUIScrollbar>();
        if (scrollbar == null) return;
        if (go.GetComponent<Slider>() != null) return;

        ConfigureScrollbar(go, scrollbar);
    }

    /// <summary>
    /// Builds a fully-wired uGUI Slider from a tk2dUIScrollbar: background
    /// (barUIItem) as targetGraphic, handle (thumbBtn/thumbTransform) as
    /// handleRect, fill (highlightProgressBar) as fillRect, plus the
    /// SendMessage-compatible onValueChanged relay. Also strips the
    /// now-useless tk2dUIItem components tk2d left on the background/handle
    /// children (drag/click detection is now handled natively by the Slider).
    ///
    /// Deliberately does NOT reparent or destroy any GameObject — the
    /// original hierarchy (including purely organizational wrappers like
    /// "BarStartPosition") is left exactly as-is; only components are
    /// added/removed. An earlier version flattened/deleted wrapper
    /// GameObjects here, which combined badly with nested prefab unpacking
    /// happening elsewhere in the same batch (reparented unrelated siblings
    /// and zeroed out Transform scale on the root) — not worth the risk for
    /// a purely cosmetic hierarchy cleanup.
    /// </summary>
    private static void ConfigureScrollbar(GameObject go, tk2dUIScrollbar scrollbar)
    {
        Debug.Log($"[Tk2dConverter]   '{go.name}': configuring Slider...");

        GameObject barGO = scrollbar.barUIItem != null ? scrollbar.barUIItem.gameObject : null;
        GameObject thumbGO = scrollbar.thumbBtn != null ? scrollbar.thumbBtn.gameObject
            : (scrollbar.thumbTransform != null ? scrollbar.thumbTransform.gameObject : null);
        GameObject progressGO = scrollbar.highlightProgressBar != null ? scrollbar.highlightProgressBar.gameObject : null;

        // The background/handle/fill children are normally converted to
        // Image by the sprite pass that runs before this one — but convert
        // them defensively here too, so wiring still works correctly
        // regardless of pass ordering (e.g. when this method is invoked
        // directly on a scrollbar whose own root already had a sprite).
        Image backgroundImage = ResolveOrConvertImage(barGO) ?? go.GetComponent<Image>();
        Image handleImage = ResolveOrConvertImage(thumbGO);
        Image fillImage = ResolveOrConvertImage(progressGO);

        GameObject sendTarget = scrollbar.SendMessageTarget;
        string sendMethod = scrollbar.SendMessageOnScrollMethodName;
        float value = Mathf.Clamp01(scrollbar.Value);
        var axis = scrollbar.scrollAxes;

        var slider = go.GetComponent<Slider>();
        if (slider == null) slider = Undo.AddComponent<Slider>(go);

        slider.direction = axis == tk2dUIScrollbar.Axes.XAxis ? Slider.Direction.LeftToRight : Slider.Direction.BottomToTop;
        slider.minValue = 0;
        slider.maxValue = 1;
        slider.wholeNumbers = false;
        slider.interactable = true;

        if (backgroundImage != null)
        {
            backgroundImage.raycastTarget = true;
            slider.targetGraphic = backgroundImage;
        }

        if (handleImage != null)
        {
            handleImage.raycastTarget = true;
            slider.handleRect = handleImage.GetComponent<RectTransform>();
        }

        if (fillImage != null)
        {
            fillImage.raycastTarget = false;
            slider.fillRect = fillImage.GetComponent<RectTransform>();
        }

        slider.SetValueWithoutNotify(value);

        // tk2d's own click/drag detection (tk2dUIItem on the track/handle)
        // is now redundant — UGUI's Slider drives everything itself. Only
        // removes components, never touches the hierarchy.
        StripTk2dUIComponents(barGO);
        StripTk2dUIComponents(thumbGO);
        StripTk2dUIComponents(progressGO);

        if (sendTarget != null && !string.IsNullOrEmpty(sendMethod))
        {
            var relay = go.GetComponent<UIEventRelay>();
            if (relay == null) relay = Undo.AddComponent<UIEventRelay>(go);
            relay.Target = sendTarget;
            relay.MethodName = sendMethod;

            UnityEventTools.AddPersistentListener(slider.onValueChanged, relay.InvokeFloat);
            Debug.Log($"[Tk2dConverter]   '{go.name}': onValueChanged → SendMessage('{sendMethod}', float) on '{sendTarget.name}' (via relay)", go);
        }

        Debug.Log($"[Tk2dConverter]   '{go.name}': Slider configured (background={backgroundImage != null}, handle={handleImage != null}, fill={fillImage != null}).", go);
    }

    /// <summary>
    /// Returns the Image already on <paramref name="go"/> (or its children,
    /// for a handle wrapper whose visible sprite is one level down), or
    /// converts it right now if it still carries a raw tk2d sprite component
    /// — makes scrollbar wiring resilient to pass ordering instead of
    /// assuming the sprite pass already ran.
    /// </summary>
    private static Image ResolveOrConvertImage(GameObject go)
    {
        if (go == null) return null;

        var existing = go.GetComponent<Image>();
        if (existing != null) return existing;

        var spr = go.GetComponent<tk2dBaseSprite>();
        if (spr != null && Convert(spr))
            return go.GetComponent<Image>();

        return go.GetComponentInChildren<Image>(true);
    }

    /// <summary>
    /// Destroys every tk2dUI*-prefixed component on a specific GameObject
    /// (not its children), respecting the same gameplay-logic exclusion list
    /// as the general purge — used to clean up known child objects (a
    /// scrollbar's background/handle/fill) whose own tk2dUIItem/tk2dUI*
    /// controls are now redundant once the parent has a working uGUI Slider.
    /// </summary>
    /// <summary>
    /// True when the component is an official tk2d UI component that can be
    /// destroyed after conversion (project-specific tk2dUI* scripts and the
    /// shared tk2dUIManager are preserved).
    /// </summary>
    private static bool IsRemovableTk2dUIComponent(Component comp)
    {
        return Tk2dSpriteAssetUtility.IsRemovableTk2dUIComponent(comp);
    }

    private static void StripTk2dUIComponents(GameObject go)
    {
        if (go == null) return;

        var components = go.GetComponents<Component>();
        foreach (var comp in components)
        {
            if (comp == null) continue;
            if (!IsRemovableTk2dUIComponent(comp)) continue;

            Undo.DestroyObjectImmediate(comp);
        }
    }

    private static void RemoveLegacyTk2dUIComponents(GameObject go)
    {
        var uiItem = go.GetComponent<tk2dUIItem>();
        var toggleComp = go.GetComponent<tk2dUIToggleButton>();

        // A toggle also has a tk2dUIItem underneath (used to detect the
        // click); in that case we treat it as a Toggle, not a plain Button.
        bool isToggle = toggleComp != null;
        bool isButton = uiItem != null && !isToggle;

        // Capture the SendMessage data BEFORE destroying the components —
        // this preserves the same click/toggle logic tk2d used, now fired
        // via UnityEvent (Button.onClick / Toggle.onValueChanged).
        GameObject sendTarget = uiItem != null ? uiItem.sendMessageTarget : null;
        string sendMethod = uiItem != null
            ? (!string.IsNullOrEmpty(uiItem.SendMessageOnReleaseMethodName)
                ? uiItem.SendMessageOnReleaseMethodName
                : uiItem.SendMessageOnClickMethodName)
            : null;

        GameObject toggleOnStateGO = isToggle ? toggleComp.onStateGO : null;
        bool toggleIsOn = isToggle && toggleComp.IsOn;
        GameObject toggleSendTarget = isToggle ? toggleComp.SendMessageTarget : null;
        string toggleSendMethod = isToggle ? toggleComp.SendMessageOnToggleMethodName : null;

        Sprite toggleHighlightedSprite = null;
        if (isToggle)
        {
            var hoverItem = FindHoverDisabledItem(go, true);
            var hoverOverGO = HoverState(hoverItem, "overStateGO");
            toggleHighlightedSprite = hoverOverGO != null ? hoverOverGO.GetComponent<Image>()?.sprite : null;
        }

        var components = go.GetComponents<Component>();
        var componentsToRemove = new List<Component>();

        foreach (var comp in components)
        {
            if (comp == null) continue;
            if (!IsRemovableTk2dUIComponent(comp))
            {
                Debug.Log($"[Tk2dConverter]   Preserving '{comp.GetType().Name}' on '{go.name}' — not a tk2d-owned visual component.", go);
                continue;
            }

            componentsToRemove.Add(comp);
        }

        Debug.Log($"[Tk2dConverter]   '{go.name}': removing {componentsToRemove.Count} tk2dUI component(s)...");

        foreach (var comp in componentsToRemove)
        {
            if (comp == null) continue;

            string compTypeName = comp.GetType().Name;
            try
            {
                Undo.DestroyObjectImmediate(comp);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Tk2dConverter]   ✗ Failed to remove '{compTypeName}' from '{go.name}': {ex.Message}", go);
            }
        }

        if (isToggle)
        {
            ConfigureToggle(go, toggleOnStateGO, toggleIsOn, toggleSendTarget, toggleSendMethod);
            ApplyToggleSpriteSwap(go, toggleHighlightedSprite);
        }
        else if (isButton)
        {
            ConfigureButtonWithAnimation(go, sendTarget, sendMethod);
        }
    }

    private static void ConfigureToggle(GameObject go, GameObject onStateGO, bool isOn, GameObject sendTarget, string sendMethod)
    {
        Debug.Log($"[Tk2dConverter]   '{go.name}': configuring Toggle...");

        var toggle = go.GetComponent<Toggle>();
        if (toggle == null)
            toggle = Undo.AddComponent<Toggle>(go);

        var background = go.GetComponent<Image>();
        if (background != null)
        {
            toggle.targetGraphic = background;
            background.raycastTarget = true;
        }

        if (onStateGO != null)
        {
            var checkGraphic = onStateGO.GetComponent<Image>();
            if (checkGraphic != null)
                toggle.graphic = checkGraphic;
        }

        toggle.isOn = isOn;

        if (sendTarget != null && !string.IsNullOrEmpty(sendMethod))
        {
            var relay = go.GetComponent<UIEventRelay>();
            if (relay == null) relay = Undo.AddComponent<UIEventRelay>(go);
            relay.Target = sendTarget;
            relay.MethodName = sendMethod;

            UnityEventTools.AddPersistentListener(toggle.onValueChanged, relay.InvokeBool);
            Debug.Log($"[Tk2dConverter]   '{go.name}': onValueChanged → SendMessage('{sendMethod}', bool) on '{sendTarget.name}' (via relay)", go);
        }
        else
        {
            Debug.LogWarning($"[Tk2dConverter]   '{go.name}': Toggle has no SendMessage target/method — onValueChanged was not wired. Configure it manually.", go);
        }
    }

    private static void ConfigureButtonWithAnimation(GameObject go, GameObject sendTarget, string sendMethod)
    {
        Debug.Log($"[Tk2dConverter]   '{go.name}': configuring Button with Animation...");

        var button = go.GetComponent<Button>();
        if (button == null)
        {
            button = Undo.AddComponent<Button>(go);
        }

        var image = go.GetComponent<Image>();
        if (image != null)
        {
            button.targetGraphic = image;
            image.raycastTarget = true;
        }

        button.transition = Selectable.Transition.Animation;

        var buttonController = FindButtonAnimatorController();

        // A button animation controller usually swaps the target Image's sprite
        // for the button frame (Normal/Highlighted/Pressed). Applying it to an
        // icon (booster, undo, menu, card...) would replace the icon with the
        // button art, so those objects only get the click wiring.
        if (buttonController != null && image != null && image.sprite != null &&
            !AnimationControllerAnimatesSprite(buttonController, image.sprite))
        {
            Debug.Log($"[Tk2dConverter]   '{go.name}': '{buttonController.name}' animates the button-frame sprite, " +
                      $"not '{image.sprite.name}' — keeping the icon, using no visual transition.", go);
            button.transition = Selectable.Transition.None;
        }
        else
        {
            var animator = go.GetComponent<Animator>();
            if (animator == null)
            {
                animator = Undo.AddComponent<Animator>(go);
            }

            if (buttonController != null)
            {
                animator.runtimeAnimatorController = buttonController;
                Debug.Log($"✓ [{go.name}] Button configured with '{buttonController.name}' AnimatorController", go);
            }
            else
            {
                // Log only — an EditorUtility.DisplayDialog here is modal and
                // interrupts/reenters the batch conversion loop, causing it to
                // appear to "stop halfway" when several buttons are selected.
                Debug.LogWarning($"✗ [{go.name}] No 'Button' AnimatorController found in the project. " +
                               "Create one via Assets > Create > Animator Controller and assign it to the Animator manually.", go);

                if (!_missingButtonControllerWarned)
                {
                    _missingButtonControllerWarned = true;
                    EditorApplication.delayCall += () =>
                    {
                        EditorUtility.DisplayDialog(
                            "AnimatorController not found",
                            "No AnimatorController named 'Button' was found in the project.\n\n" +
                            "One or more converted buttons ended up without an animation assigned " +
                            "(see the Console warnings for the full list).\n\n" +
                            "Create an Animator Controller (Assets > Create > Animator Controller), " +
                            "name it with 'Button' in the name, define the Normal/Highlighted/" +
                            "Pressed/Disabled states, and assign it manually to each button's Animator component.",
                            "OK");
                    };
                }
            }
        }

        if (sendTarget != null && !string.IsNullOrEmpty(sendMethod))
        {
            var relay = go.GetComponent<UIEventRelay>();
            if (relay == null) relay = Undo.AddComponent<UIEventRelay>(go);
            relay.Target = sendTarget;
            relay.MethodName = sendMethod;

            UnityEventTools.AddPersistentListener(button.onClick, relay.Invoke);
            Debug.Log($"[Tk2dConverter]   '{go.name}': onClick → SendMessage('{sendMethod}') on '{sendTarget.name}' (via relay)", go);
        }
        else
        {
            Debug.LogWarning($"[Tk2dConverter]   '{go.name}': no SendMessage target/method — onClick was not wired. Configure it manually.", go);
        }
    }

    private static RuntimeAnimatorController FindButtonAnimatorController()
    {
        string[] guids = AssetDatabase.FindAssets("Button t:AnimatorController");

        if (guids.Length == 0)
            return null;

        foreach (var guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(path);
            if (controller != null)
            {
                Debug.Log($"[Button] Found AnimatorController: {path}");
                return controller;
            }
        }

        return null;
    }

    /// <summary>
    /// True when any clip in the controller animates <c>Image.m_Sprite</c> to
    /// the given sprite — i.e. the controller is meant for a button whose image
    /// is the button frame itself.
    /// </summary>
    private static bool AnimationControllerAnimatesSprite(RuntimeAnimatorController controller, Sprite sprite)
    {
        if (controller == null || sprite == null) return false;

        foreach (var clip in controller.animationClips)
        {
            if (clip == null) continue;

            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                if (binding.propertyName != "m_Sprite") continue;

                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                foreach (var key in keys)
                    if (key.value == sprite)
                        return true;
            }
        }

        return false;
    }

    /// <summary>Starts a new conversion batch (used by the router menu).</summary>
    internal static void BeginCanvasBatch()
    {
        CreatedCanvases.Clear();
        _batchCanvas = null;
    }

    /// <summary>
    /// Applies the CanvasScaler immediately and re-centers the overlay canvas
    /// on the current game view, so the converted layout is already correct in
    /// the editor right after conversion (a freshly created canvas otherwise
    /// keeps a stale screen rect until the next editor update).
    /// </summary>
    internal static void RefreshCreatedCanvases()
    {
        if (CreatedCanvases.Count == 0) return;

        Canvas.ForceUpdateCanvases();

        foreach (var canvas in CreatedCanvases)
        {
            if (canvas == null) continue;
            if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                canvas.transform.position = new Vector3(
                    Screen.width * 0.5f,
                    Screen.height * 0.5f,
                    0f);
            }
        }

        CreatedCanvases.Clear();
    }

    internal static void EnsureCanvasParent(GameObject go)
    {
        if (go == null) return;
        UnpackIfPrefabInstance(go);

        if (go.GetComponentInParent<Canvas>() != null) return;

        // Reparenting preserves the world position, so the canvas must make
        // 1 canvas unit equal 1 tk2d world unit. A tk2d camera keeps a fixed
        // orthographic size, so the world height (2 * orthoSize) is always
        // visible and everything scales with the screen height — the equivalent
        // CanvasScaler setup is ScaleWithScreenSize matched to height, with the
        // world height as the reference height. (ConstantPixelSize with a
        // baked scaleFactor would freeze the HUD at the editor's resolution.)
        var camera = ResolveSceneCamera();
        Vector3 worldPosition = go.transform.position;
        Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;

        // One canvas per batch: converting several HUD roots of the same camera
        // must not create several overlapping overlay canvases (they would all
        // share sortingOrder 0 and the sibling order would decide the layering).
        Canvas canvas = _batchCanvas;

        if (canvas == null)
        {
            float referenceHeight = camera != null && camera.orthographic && camera.orthographicSize > 0f
                ? camera.orthographicSize * 2f
                : 960f;

            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 16f / 9f;

            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = canvasGO.GetComponent<CanvasScaler>();

            if (Tk2dPorterSettings.Instance.canvasScaleMode == Tk2dPorterSettings.CanvasScaleMode.ConstantPixelSize &&
                camera != null && camera.orthographic && camera.orthographicSize > 0f)
            {
                // Legacy mode: freeze the canvas at the tk2d camera's current
                // pixels-per-unit (kept for projects that need a constant HUD
                // scale instead of scaling with the screen height).
                float pixelsPerUnit = Screen.height / (2f * camera.orthographicSize);
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.scaleFactor = pixelsPerUnit > 0f ? pixelsPerUnit : 1f;

                Debug.Log($"[Tk2dConverter] Created Canvas '{canvasGO.name}' — ConstantPixelSize {scaler.scaleFactor:0.####} " +
                          "(1 canvas unit = 1 tk2d world unit at the current game view).");
            }
            else
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(referenceHeight * aspect, referenceHeight);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 1f; // match height, exactly like the tk2d camera

                Debug.Log($"[Tk2dConverter] Created Canvas '{canvasGO.name}' — reference {scaler.referenceResolution.x:0}x{scaler.referenceResolution.y:0}, " +
                          "match=height (1 canvas unit = 1 tk2d world unit at any resolution).");
            }

            // An overlay canvas is screen-space and must be a root object;
            // nesting it under the converted hierarchy would make Unity fight
            // over its position every frame.
            canvasGO.transform.SetParent(null, false);
            canvasGO.transform.SetAsLastSibling();
            Undo.RegisterCreatedObjectUndo(canvasGO, "Create Canvas");

            CreatedCanvases.Add(canvas);
            _batchCanvas = canvas;
        }

        // Reparent WITHOUT preserving the world position: an overlay canvas'
        // world origin is the bottom-left of the screen, not the camera's world
        // origin. Reproducing tk2d's layout means "1 canvas unit = 1 world
        // unit, with the canvas center at the camera's position", so the local
        // position is simply world − camera (xy). Roots are appended in
        // selection order, which becomes the uGUI draw order.
        go.transform.SetParent(canvas.transform, false);
        go.transform.localPosition = new Vector3(worldPosition.x - cameraPosition.x,
                                                  worldPosition.y - cameraPosition.y,
                                                  0f);
    }

    /// <summary>
    /// The camera tk2d was rendering through (prefers a scene tk2dUICamera host,
    /// then Camera.main), used to reproduce its orthographic size in the canvas.
    /// </summary>
    private static Camera ResolveSceneCamera()
    {
        foreach (var uiCamera in Resources.FindObjectsOfTypeAll<tk2dUICamera>())
        {
            if (uiCamera == null || uiCamera.gameObject == null) continue;
            if (!uiCamera.gameObject.scene.IsValid()) continue; // prefab asset, not a scene object

            var host = uiCamera.GetComponent<Camera>();
            if (host != null && host.isActiveAndEnabled)
                return host;
        }

        return Camera.main;
    }

    internal static void UnpackIfPrefabInstance(GameObject go)
    {
        Tk2dSpriteAssetUtility.UnpackIfPrefabInstance(go);
    }

    private static void EnsureRectTransform(GameObject go)
    {
        var rt = go.GetComponent<RectTransform>();
        if (rt != null) return;

        var t = go.transform;
        Vector3 pos = t.localPosition;
        Vector3 rot = t.localEulerAngles;
        Vector3 scale = t.localScale;

        rt = Undo.AddComponent<RectTransform>(go);

        rt.localPosition = pos;
        rt.localEulerAngles = rot;
        rt.localScale = scale;
        rt.anchorMin = Vector2.one * 0.5f;
        rt.anchorMax = Vector2.one * 0.5f;
        rt.pivot = Vector2.one * 0.5f;
    }

    private static void SetupCanvasSorting(GameObject go, int sortingOrder)
    {
        if (sortingOrder == 0) return;

        var canvas = go.GetComponentInParent<Canvas>();
        if (canvas == null) return;

        if (canvas.sortingOrder == 0)
        {
            canvas.sortingOrder = sortingOrder;
        }
        else
        {
            var childCanvas = go.AddComponent<Canvas>();
            childCanvas.overrideSorting = true;
            childCanvas.sortingOrder = sortingOrder;
            if (go.GetComponent<CanvasScaler>() == null)
                go.AddComponent<CanvasScaler>();
            if (go.GetComponent<GraphicRaycaster>() == null)
                go.AddComponent<GraphicRaycaster>();
        }
    }
}
