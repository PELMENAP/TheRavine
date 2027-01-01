using UnityEditor;
using UnityEngine;
using TheRavine.SFX.Audio;

// Binds the clips of Assets/Audio to SFXLibrary and AmbientLibrary and gives the ambience enough voices.
// On Play it runs once for each Revision, so a field the author has emptied stays empty; the menu fills empty fields again at any time.
public static class SoundBindingSetup
{
    // Raise when clips are added below.
    private const int Revision = 2;
    private const string Tag = "[SoundBindingSetup]";
    private const string MenuPath = "Tools/TheRavine/Setup/Audio/Bind sounds";
    private const string SfxPath = "Assets/Scripts/SFX/SFXSounds/SFXLibrary.asset";
    private const string AmbientPath = "Assets/Scripts/SFX/AmbientSounds/AmbientLibrary.asset";
    private const string UiPath = "Assets/Scripts/SFX/UISounds/UISoundLibrary.asset";
    private const string ServicePath = "Assets/Prefabs/MainPrefabs/IOMainPrefab.prefab";
    private const string Environment = "Assets/Audio/Environment/";
    private const string Foley = "Assets/Audio/SFX/Foley/";
    private const string Ui = "Assets/Audio/UI/";
    private const string Casino = "Assets/Audio/SFX/Casino/";

    private readonly struct UiEntry
    {
        public readonly UISoundType Type;
        public readonly float Volume;
        public readonly float PitchMin;
        public readonly float PitchMax;
        public readonly string[] Clips;

        public UiEntry(UISoundType type, float volume, float pitchMin, float pitchMax, params string[] clips)
        {
            Type = type;
            Volume = volume;
            PitchMin = pitchMin;
            PitchMax = pitchMax;
            Clips = clips;
        }
    }

    private readonly struct Cue
    {
        public readonly SoundCue Id;
        public readonly SoundSurface Surface;
        public readonly float Gain;
        public readonly string[] Clips;

        public Cue(SoundCue id, SoundSurface surface, float gain, params string[] clips)
        {
            Id = id;
            Surface = surface;
            Gain = gain;
            Clips = clips;
        }
    }

    private static readonly string[] Laps = Series(Environment + "Water_Lap", 3);
    private static readonly string[] Strikes = Series(Foley + "Strike", 3);
    private static readonly string[] BuildWood = Series(Foley + "Build_Wood", 3);
    private static readonly string[] BuildStone = Series(Foley + "Build_Stone", 3);

    private static readonly Cue[] Cues =
    {
        new(SoundCue.Footstep, SoundSurface.Water, 0.42f, Series(Foley + "Wade", 4)),
        new(SoundCue.Footstep, SoundSurface.Mud, 0.45f, Series(Foley + "Step_Mud", 4)),
        new(SoundCue.Footstep, SoundSurface.Snow, 0.5f, Series(Foley + "Step_Snow", 4)),
        new(SoundCue.Land, SoundSurface.Water, 0.75f, Series(Foley + "Wade", 4)),
        new(SoundCue.WaterRipple, SoundSurface.Water, 0.3f, Laps),
        new(SoundCue.Attack, SoundSurface.Unknown, 0.5f, Strikes),
        new(SoundCue.Damage, SoundSurface.Unknown, 0.7f, Strikes),
        new(SoundCue.Burn, SoundSurface.Unknown, 0.6f, Series(Foley + "Burn", 3)),
        new(SoundCue.WindHit, SoundSurface.Unknown, 0.8f, Series(Foley + "Gust_Hit", 3)),
        new(SoundCue.LightningHit, SoundSurface.Unknown, 0.9f, Series(Foley + "Shock", 3)),
        new(SoundCue.Eat, SoundSurface.Unknown, 0.5f, Series(Foley + "Eat", 4)),
        new(SoundCue.Breath, SoundSurface.Unknown, 0.3f, Series(Foley + "Breath", 2)),
        new(SoundCue.Break, SoundSurface.Rock, 0.7f, Series(Foley + "Break_Stone", 4)),
        new(SoundCue.Break, SoundSurface.Wood, 0.65f, Series(Foley + "Break_Wood", 4)),
        new(SoundCue.Build, SoundSurface.Unknown, 0.65f, BuildWood[0], BuildWood[1], BuildStone[0], BuildStone[1]),
        new(SoundCue.Build, SoundSurface.Rock, 0.65f, BuildStone),
        new(SoundCue.Build, SoundSurface.Wood, 0.65f, BuildWood),
        new(SoundCue.PlaceBlock, SoundSurface.Rock, 0.6f, BuildStone),
        new(SoundCue.PlaceBlock, SoundSurface.Wood, 0.6f, BuildWood),
    };

    private static readonly (string Field, string Path)[] Loops =
    {
        ("streamLoop.Clip", Environment + "River_Stream.ogg"),
        ("rainLoop.Clip", Environment + "Rain_Ground.ogg"),
        ("blazeLoop.Clip", Environment + "Wildfire_Roar.ogg"),
        ("foliageLoop.Clip", Environment + "Foliage_Rustle.ogg"),
        ("cricketLoop.Clip", Environment + "Night_Crickets.ogg"),
        ("tornadoLoop.Clip", Environment + "Tornado_Roar.ogg"),
        ("wildWindLoop.Clip", Environment + "Wind_Howl.ogg"),
    };

    private static readonly (string Field, string[] Paths)[] Shots =
    {
        ("birdCalls.AlarmClips", Series(Environment + "Bird_Alarm", 3)),
        ("birdCalls.WingClips", Series(Environment + "Wing_Takeoff", 3)),
        ("rockfall.Clips", Series(Environment + "Rockfall", 3, ".ogg")),
    };

    private static readonly UiEntry[] UiEntries =
    {
        new(UISoundType.Click, 0.45f, 0.96f, 1.04f, Ui + "UI_Click_02.ogg", Ui + "UI_Button.ogg"),
        new(UISoundType.Hover, 0.22f, 0.98f, 1.02f, Ui + "UI_Hover_01.ogg", Ui + "UI_Hover_02.ogg"),
        new(UISoundType.Confirm, 0.58f, 1f, 1f, Ui + "UI_Confirm_02.ogg"),
        new(UISoundType.Open, 0.38f, 0.98f, 1.02f, Ui + "UI_Open_01.ogg"),
        new(UISoundType.Close, 0.35f, 0.98f, 1.02f, Ui + "UI_Close_01.ogg"),
        new(UISoundType.Success, 0.55f, 1f, 1f, Ui + "UI_Success_01.ogg"),
        new(UISoundType.Error, 0.52f, 1f, 1f, Ui + "UI_Error_01.ogg"),
        new(UISoundType.Notification, 0.4f, 1f, 1f, Series(Ui + "UI_Notification", 5, ".ogg")),
        new(UISoundType.Terminal, 0.35f, 0.95f, 1.05f, Ui + "UI_Terminal_01.ogg", Ui + "UI_Terminal_02.ogg"),
        new(UISoundType.Coin, 0.55f, 0.97f, 1.03f, Casino + "Money_Counter.ogg"),
        new(UISoundType.Reward, 0.65f, 1f, 1f, Casino + "Slot_Reward.ogg"),
    };

    private const string CaveClip = Environment + "Crystalline_Cave.ogg";

    [InitializeOnLoadMethod]
    private static void Register()
    {
        EditorApplication.playModeStateChanged -= OnPlayMode;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private static void OnPlayMode(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.ExitingEditMode || Application.isBatchMode) return;
        if (IsStale()) Install();
        if (MusicBindingSetup.IsStale()) MusicBindingSetup.Install();
    }

    private static bool IsStale()
    {
        var sfx = AssetDatabase.LoadAssetAtPath<SFXLibrary>(SfxPath);
        var ambient = AssetDatabase.LoadAssetAtPath<AmbientLibrary>(AmbientPath);
        var ui = AssetDatabase.LoadAssetAtPath<UISoundLibrary>(UiPath);
        return (sfx != null && sfx.BoundRevision < Revision)
            || (ambient != null && ambient.BoundRevision < Revision)
            || (ui != null && ui.BoundRevision < Revision);
    }

    [MenuItem(MenuPath)]
    public static void InstallAll()
    {
        Install();
        MusicBindingSetup.Install();
    }

    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        int bound = BindCues() + BindAmbience() + BindUI();
        bool widened = WidenAmbience();
        if (bound > 0 || widened) Debug.Log($"{Tag} {bound} sounds bound, ambience voices {(widened ? "raised" : "unchanged")}");
    }

    private static int BindCues()
    {
        if (!TryOpen(SfxPath, out SerializedObject library)) return 0;
        SerializedProperty entries = library.FindProperty("cueEntries");
        int bound = 0;
        foreach (Cue cue in Cues)
        {
            SerializedProperty entry = Find(entries, cue.Id, cue.Surface);
            if (entry != null)
            {
                SerializedProperty present = entry.FindPropertyRelative("Clips");
                if (HasClip(present)) continue;
                if (!Fill(present, cue.Clips)) continue;
            }
            else
            {
                AudioClip[] clips = Load(cue.Clips);
                if (clips == null) continue;
                entry = entries.GetArrayElementAtIndex(entries.arraySize++);
                Assign(entry.FindPropertyRelative("Clips"), clips);
                entry.FindPropertyRelative("Cue").intValue = (int)cue.Id;
                entry.FindPropertyRelative("Surface").intValue = (int)cue.Surface;
                bool step = cue.Id == SoundCue.Footstep;
                entry.FindPropertyRelative("PitchMin").floatValue = 0.92f;
                entry.FindPropertyRelative("PitchMax").floatValue = 1.08f;
                entry.FindPropertyRelative("SizePitch").floatValue = 0f;
                entry.FindPropertyRelative("SizeGain").floatValue = step ? 0.14f : 0f;
                entry.FindPropertyRelative("SpeedPitch").floatValue = 0f;
                entry.FindPropertyRelative("SpeedGain").floatValue = step ? 0.25f : 0f;
            }
            entry.FindPropertyRelative("Gain").floatValue = cue.Gain;
            bound++;
        }
        Save(library);
        return bound;
    }

    private static int BindAmbience()
    {
        if (!TryOpen(AmbientPath, out SerializedObject library)) return 0;
        int bound = 0;
        foreach ((string field, string path) in Loops)
        {
            SerializedProperty clip = library.FindProperty(field);
            if (clip == null || clip.objectReferenceValue != null) continue;
            clip.objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip.objectReferenceValue != null) bound++;
            else Debug.LogWarning($"{Tag} no clip at {path}");
        }
        foreach ((string field, string[] paths) in Shots)
        {
            SerializedProperty clips = library.FindProperty(field);
            if (clips != null && !HasClip(clips) && Fill(clips, paths)) bound++;
        }
        bound += BindCave(library);
        Save(library);
        return bound;
    }

    private static int BindCave(SerializedObject library)
    {
        SerializedProperty configs = library.FindProperty("configs");
        if (configs == null) return 0;
        for (int i = 0; i < configs.arraySize; i++)
            if (Field(configs.GetArrayElementAtIndex(i), "Type").intValue == (int)AmbientType.Cave) return 0;

        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(CaveClip);
        if (clip == null)
        {
            Debug.LogWarning($"{Tag} no clip at {CaveClip}");
            return 0;
        }
        SerializedProperty config = configs.GetArrayElementAtIndex(configs.arraySize++);
        Field(config, "Type").intValue = (int)AmbientType.Cave;
        Field(config, "AutoTransition").boolValue = true;
        SerializedProperty layers = Field(config, "Layers");
        layers.arraySize = 1;
        SerializedProperty layer = layers.GetArrayElementAtIndex(0);
        Field(layer, "Name").stringValue = "Cave";
        Field(layer, "AudioChannel").intValue = (int)AudioChannel.SFX;
        SerializedProperty clips = Field(layer, "Clips");
        clips.arraySize = 1;
        clips.GetArrayElementAtIndex(0).objectReferenceValue = clip;
        Field(layer, "Volume").floatValue = 0.4f;
        Field(layer, "MinDelay").floatValue = 12f;
        Field(layer, "MaxDelay").floatValue = 28f;
        Field(layer, "FadeSpeed").floatValue = 3f;
        Field(layer, "Crossfade").boolValue = true;
        Field(layer, "DelayIsFirst").boolValue = false;
        Field(layer, "Priority").intValue = 0;
        return 1;
    }

    private static int BindUI()
    {
        if (!TryOpen(UiPath, out SerializedObject library)) return 0;
        SerializedProperty sounds = library.FindProperty("sounds");
        int bound = 0;
        foreach (UiEntry spec in UiEntries)
        {
            SerializedProperty entry = null;
            for (int i = 0; i < sounds.arraySize && entry == null; i++)
                if (Field(sounds.GetArrayElementAtIndex(i), "Type").intValue == (int)spec.Type)
                    entry = sounds.GetArrayElementAtIndex(i);

            AudioClip[] loaded = Load(spec.Clips);
            if (loaded == null) continue;

            if (entry == null)
            {
                entry = sounds.GetArrayElementAtIndex(sounds.arraySize++);
                Field(entry, "Type").intValue = (int)spec.Type;
                Field(entry, "Volume").floatValue = spec.Volume;
                Field(entry, "PitchMin").floatValue = spec.PitchMin;
                Field(entry, "PitchMax").floatValue = spec.PitchMax;
                Field(entry, "Priority").intValue = 0;
                Assign(Field(entry, "Clips"), loaded);
                bound += loaded.Length;
                continue;
            }

            SerializedProperty clips = Field(entry, "Clips");
            for (int i = 0; i < loaded.Length; i++)
            {
                if (ContainsClip(clips, loaded[i])) continue;
                clips.GetArrayElementAtIndex(clips.arraySize++).objectReferenceValue = loaded[i];
                bound++;
            }
        }
        Save(library);
        return bound;
    }

    private static SerializedProperty Field(SerializedProperty owner, string name) => owner.FindPropertyRelative($"<{name}>k__BackingField");

    private static bool ContainsClip(SerializedProperty array, AudioClip clip)
    {
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == clip) return true;
        return false;
    }

    private static bool WidenAmbience()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ServicePath);
        var service = prefab != null ? prefab.GetComponentInChildren<AudioService>(true) : null;
        if (service == null) return false;

        int voices = 0;
        foreach (VoiceCategoryRule rule in VoiceBudgetSettings.DefaultRules())
            if (rule.Category == VoiceCategory.Ambience) voices = rule.Max;

        var so = new SerializedObject(service);
        SerializedProperty rules = so.FindProperty("budgetSettings.rules");
        bool changed = false;
        for (int i = 0; rules != null && i < rules.arraySize; i++)
        {
            SerializedProperty rule = rules.GetArrayElementAtIndex(i);
            SerializedProperty max = rule.FindPropertyRelative("Max");
            if (rule.FindPropertyRelative("Category").intValue != (int)VoiceCategory.Ambience || max.intValue >= voices) continue;
            max.intValue = voices;
            changed = true;
        }
        if (!changed) return false;
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SavePrefabAsset(prefab);
        return true;
    }

    private static bool TryOpen(string path, out SerializedObject so)
    {
        var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
        so = asset != null ? new SerializedObject(asset) : null;
        if (so == null) Debug.LogError($"{Tag} no library at {path}");
        return so != null;
    }

    private static SerializedProperty Find(SerializedProperty entries, SoundCue cue, SoundSurface surface)
    {
        for (int i = 0; i < entries.arraySize; i++)
        {
            SerializedProperty entry = entries.GetArrayElementAtIndex(i);
            if (entry.FindPropertyRelative("Cue").intValue == (int)cue && entry.FindPropertyRelative("Surface").intValue == (int)surface) return entry;
        }
        return null;
    }

    private static bool HasClip(SerializedProperty clips)
    {
        for (int i = 0; i < clips.arraySize; i++)
            if (clips.GetArrayElementAtIndex(i).objectReferenceValue != null) return true;
        return false;
    }

    // Saves this library alone: SaveAssets would also write every other asset that happens to be dirty.
    private static void Save(SerializedObject library)
    {
        library.FindProperty("boundRevision").intValue = Revision;
        library.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(library.targetObject);
        AssetDatabase.SaveAssetIfDirty(library.targetObject);
    }

    private static bool Fill(SerializedProperty array, string[] paths)
    {
        AudioClip[] clips = Load(paths);
        if (clips == null) return false;
        Assign(array, clips);
        return true;
    }

    private static void Assign(SerializedProperty array, AudioClip[] clips)
    {
        array.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
    }

    private static AudioClip[] Load(string[] paths)
    {
        var clips = new AudioClip[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            clips[i] = AssetDatabase.LoadAssetAtPath<AudioClip>(paths[i]);
            if (clips[i] != null) continue;
            Debug.LogWarning($"{Tag} no clip at {paths[i]}");
            return null;
        }
        return clips;
    }

    private static string[] Series(string stem, int count, string extension = ".wav")
    {
        var paths = new string[count];
        for (int i = 0; i < count; i++) paths[i] = $"{stem}_{i + 1:00}{extension}";
        return paths;
    }
}
