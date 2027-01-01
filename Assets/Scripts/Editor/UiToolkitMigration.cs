using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Inventory;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Convert the owning prefabs, including their overrides, before deleting any nested layout.
public static class UiToolkitMigration
{
    private const string Systems = "Assets/Prefabs/MainPrefabs/MainSystems.prefab";
    private const string Input = "Assets/Prefabs/MainPrefabs/IOMainPrefab.prefab";
    private const string BootstrapPath = "Assets/Prefabs/MainPrefabs/Bootstrap.prefab";
    private const string Fade = "Assets/Resources/Objects/Fader.prefab";
    private const string Menu = "Assets/Scenes/Menu.unity";
    private const string Free = "Assets/Scenes/TestScene/FreeScene.unity";
    private const string Layouts = "Assets/Prefabs/Canvases/";
    private const string Gestures = "Assets/Scripts/Terminal/PDollar/Prefabs/";

    private static IEnumerable<string> LegacyPrefabs()
    {
        string[] names =
        {
            "Canvases/MenuCanvas", "Canvases/ClobalCanvas", "Canvases/InventoryCanvas", "Canvases/TerminalCanvas",
            "ContextMenu", "WorldItem", "UISlot", "Group", "InputField (TMP)", "Text",
            "Buttons/CreateNew", "Buttons/Submit", "Buttons/None", "Toggles/SettingsToggle",
            "Lines/LineHeader Variant", "Lines/LineWithDropdown", "Lines/LineWithInputField",
            "Lines/LineWithSlider", "Lines/LineWithToggle", "Lines/Scroll View", "Lines/Toggle"
        };
        foreach (var name in names) yield return Layouts + name + ".prefab";
        yield return Gestures + "GestureCanvas.prefab";
        yield return Gestures + "Gesture.prefab";
    }

    [MenuItem("Tools/TheRavine/UI/Migrate to UI Toolkit")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Exit Play Mode and Prefab Mode before migrating UI.");

        var remove = new HashSet<string>(LegacyPrefabs().Where(File.Exists));
        if (remove.Count == 0) return;
        var setup = EditorSceneManager.GetSceneManagerSetup();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isDirty || string.IsNullOrEmpty(scene.path))
                throw new InvalidOperationException("Save open scenes before migrating UI.");
        }

        string backup = Path.Combine("Temp", "UiMigration", Guid.NewGuid().ToString("N"));
        var files = new[] { Systems, Input, BootstrapPath, Fade, Menu, Free }.Concat(remove)
            .SelectMany(path => new[] { path, path + ".meta" }).ToArray();
        foreach (string file in files)
        {
            string copy = Path.Combine(backup, file);
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(file, copy);
        }

        try
        {
            EditScene(Menu, MigrateMenu);
            EditScene(Free, MigrateFreeScene);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.ForceReserializeAssets(new[] { BootstrapPath }, ForceReserializeAssetsOptions.ReserializeAssets);
            EditPrefab(Systems, MigrateSystems);
            EditPrefab(Input, MigrateInput);
            EditPrefab(Fade, MigrateFade);
            ValidatePrefabs();

            var retained = AssetDatabase.GetAllAssetPaths().Where(path => path.StartsWith("Assets/") &&
                !remove.Contains(path) && (path.EndsWith(".prefab") || path.EndsWith(".unity") || path.EndsWith(".asset")));
            foreach (string path in retained)
                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                    if (remove.Contains(dependency))
                        throw new InvalidOperationException($"{path} still uses {dependency}.");

            foreach (string path in remove)
                if (!AssetDatabase.DeleteAsset(path)) throw new IOException("Cannot delete " + path);
            Debug.Log($"Migrated UI controllers and removed {remove.Count} prefabs. Backup in {backup}.");
        }
        catch
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (string file in files) File.Copy(Path.Combine(backup, file), file, true);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            throw;
        }
        finally
        {
            EditorSceneManager.RestoreSceneManagerSetup(setup);
        }
    }

    private static void EditScene(string path, Action<GameObject[]> convert)
    {
        var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        convert(scene.GetRootGameObjects());
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Cannot save " + path);
    }

    private static void EditPrefab(string path, Func<GameObject, GameObject> convert)
    {
        var original = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var root = convert(original);
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) throw new IOException("Cannot save " + path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(original);
        }
    }

    private static GameObject Host(string name, GameObject parent)
    {
        var host = new GameObject(name);
        if (parent != null)
        {
            if (host.scene != parent.scene) SceneManager.MoveGameObjectToScene(host, parent.scene);
            host.transform.SetParent(parent.transform, false);
        }
        return host;
    }

    private static T Copy<T>(GameObject layout, GameObject host) where T : MonoBehaviour
    {
        var source = layout.GetComponentsInChildren<T>(true).Single();
        var copy = host.GetComponent<T>() ?? host.AddComponent<T>();
        EditorUtility.CopySerializedManagedFieldsOnly(source, copy);
        return copy;
    }

    private static void Link(Component owner, string field, Object value)
    {
        using var data = new SerializedObject(owner);
        data.FindProperty(field).objectReferenceValue = value;
        data.ApplyModifiedPropertiesWithoutUndo();
        if (PrefabUtility.IsPartOfPrefabInstance(owner)) PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
    }

    private static void Require(Component owner, params string[] fields)
    {
        using var data = new SerializedObject(owner);
        foreach (string field in fields)
            if (data.FindProperty(field).objectReferenceValue == null)
                throw new InvalidOperationException($"Missing {owner.name}.{field}.");
    }

    private static void ClearOverrides(GameObject instance, params string[] obsolete)
    {
        var changes = PrefabUtility.GetPropertyModifications(instance);
        if (changes == null) return;
        PrefabUtility.SetPropertyModifications(instance, changes.Where(change => !obsolete.Contains(change.propertyPath)).ToArray());
    }

    private static void MigrateMenu(GameObject[] roots)
    {
        var old = roots.Single(go => go.name == "MenuCanvas");
        var menu = Host("Menu", null);
        Require(Copy<MenuMainScript>(old, menu), "cameraData");
        Require(Copy<NetworkUIController>(old, menu), "transport");
        Copy<SettingsUI>(old, menu);
        Copy<WorldManagerUI>(old, menu);
        Copy<WorldSettingsUI>(old, menu);
        ClearOverrides(roots.Single(go => go.GetComponent<GameInitializer>() != null), "graphyManager");
        Object.DestroyImmediate(old);
    }

    private static void MigrateFreeScene(GameObject[] roots)
    {
        var old = roots.Single(go => go.name == "ClobalCanvas");
        MigratePause(old, null);
        ClearOverrides(roots.Single(go => go.GetComponent<GameStateMachine>() != null), "help", "ui", "inventoryCanvas", "toMenuPauseButton");
        RemoveEventSystem(roots.Single(go => go.GetComponent<EventSystem>() != null));
        Object.DestroyImmediate(old);
    }

    private static PauseUI MigratePause(GameObject old, GameObject parent)
    {
        var pause = Copy<PauseUI>(old, Host("Pause", parent));
        Require(pause, "EnterRef", "QuitRef");
        Copy<Joystick>(old, Host("Mobile controls", parent));
        return pause;
    }

    private const string Initial = "scriptsLoadedOnInitialState";
    private const string Loading = "scriptsLoadedOnLoadingState";

    private static string ServicePath(GameStateMachine state, string phase, Component service)
    {
        if (service == null) throw new InvalidOperationException($"Missing controller for {phase}.");
        using var data = new SerializedObject(state);
        var services = data.FindProperty(phase);
        for (int i = 0; i < services.arraySize; i++)
        {
            var entry = services.GetArrayElementAtIndex(i);
            if (entry.objectReferenceValue == service) return entry.propertyPath;
        }
        throw new InvalidOperationException($"Missing {service.name} in {phase}.");
    }

    private static GameObject MigrateSystems(GameObject root)
    {
        var state = root.GetComponentInChildren<GameStateMachine>(true);
        ClearOverrides(state.gameObject, "help", "ui", "inventoryCanvas", "toMenuPauseButton");
        var global = root.transform.Find("ClobalCanvas").gameObject;
        var old = root.transform.Find("InventoryCanvas").gameObject;
        var host = Host("Inventory", root);
        var inventory = Copy<UIInventory>(old, host);
        var drag = Copy<UIDragger>(old, host);
        var craft = Copy<CraftService>(old, host);
        Link(craft, "craftPresenter", Copy<CraftPresenter>(old, host));
        Link(drag, "_uiInventory", inventory);
        Link(drag, "contextMenu", Copy<UIItemContextMenu>(old, host));
        Link(inventory, "craftService", craft);
        Link(inventory, "uIDragger", drag);
        Link(inventory, "inventoryInputHandler", Copy<InventoryInputHandler>(old, host));
        Link(state, ServicePath(state, Initial, old.GetComponentInChildren<UIInventory>(true)), inventory);
        Link(state, ServicePath(state, Loading, global.GetComponentInChildren<PauseUI>(true)), MigratePause(global, root));
        Object.DestroyImmediate(old);
        Object.DestroyImmediate(global);
        return root;
    }

    private static void RemoveEventSystem(GameObject host)
    {
        foreach (var module in host.GetComponents<BaseInputModule>()) Object.DestroyImmediate(module);
        Object.DestroyImmediate(host.GetComponent<EventSystem>());
        if (host.transform.childCount == 0 && host.GetComponents<Component>().Length == 1) Object.DestroyImmediate(host);
    }

    private static GameObject MigrateInput(GameObject root)
    {
        var old = root.transform.Find("TerminalCanvas").gameObject;
        var host = Host("Terminal", root);
        var terminal = Copy<Terminal>(old, host);
        Link(terminal, "scriptEditor", Copy<ScriptEditorPresenter>(old, host));
        Link(terminal, "inputUI", Copy<RiveInputUI>(old, host));
        Link(root.GetComponent<GameInitializer>(), "terminal", terminal);
        var gestures = Host("Gestures", root);
        Link(Copy<GestureRecognizer>(old, gestures), "libraryView", Copy<GestureLibraryView>(old, gestures));
        Object.DestroyImmediate(old);
        RemoveEventSystem(root);
        return root;
    }

    private static GameObject MigrateFade(GameObject old)
    {
        var host = Host(old.name, null);
        if (host.scene != old.scene) SceneManager.MoveGameObjectToScene(host, old.scene);
        var original = old.GetComponentInChildren<Camera>(true);
        var camera = Host(original.name, host).AddComponent<Camera>();
        camera.gameObject.layer = original.gameObject.layer;
        camera.CopyFrom(original);
        Copy<UniversalAdditionalCameraData>(original.gameObject, camera.gameObject);
        Link(Copy<FaderOnTransit>(old, host), "_camera", camera);
        return host;
    }

    private static void ValidatePrefabs()
    {
        var systems = AssetDatabase.LoadAssetAtPath<GameObject>(Systems);
        var input = AssetDatabase.LoadAssetAtPath<GameObject>(Input);
        var fade = AssetDatabase.LoadAssetAtPath<GameObject>(Fade);
        foreach (var root in new[] { systems, input, fade })
            if (root.GetComponentInChildren<Canvas>(true) != null || root.GetComponentInChildren<EventSystem>(true) != null)
                throw new InvalidOperationException($"Legacy UI remains on {root.name}.");

        var state = systems.GetComponentInChildren<GameStateMachine>(true);
        var inventory = systems.GetComponentInChildren<UIInventory>(true);
        ServicePath(state, Initial, inventory);
        ServicePath(state, Loading, systems.GetComponentInChildren<PauseUI>(true));
        Require(inventory, "dataItems", "craftService", "uIDragger", "inventoryInputHandler");
        using var data = new SerializedObject(inventory);
        if (data.FindProperty("slotKinds").arraySize == 0) throw new InvalidOperationException("Empty inventory layout.");
        Require(inventory.GetComponent<InventoryInputHandler>(), "enterToggleAction", "quitToggleAction", "selectSlot");
        Require(inventory.GetComponent<CraftService>(), "craftPresenter");
        Require(inventory.GetComponent<UIDragger>(), "_uiInventory", "contextMenu");
        Require(input.GetComponent<GameInitializer>(), "terminal", "inputAsset");
        Require(input.GetComponentInChildren<Terminal>(true), "scriptEditor", "inputUI");
        Require(input.GetComponentInChildren<GestureRecognizer>(true), "libraryView", "pointerPosition", "pointerContact", "gestureAreaEnable", "gestureRecognizeEnable");
        Require(fade.GetComponent<FaderOnTransit>(), "_camera", "hintList");
    }
}
