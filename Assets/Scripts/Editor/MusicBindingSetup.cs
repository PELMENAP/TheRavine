using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Fills MusicLibrary and RadioLibrary from the folders of Assets/Audio, so a new song only has to be put into its folder.
// It adds what is missing and drops what is gone; the volume and the fades of a track that is there stay as they were tuned.
public static class MusicBindingSetup
{
    // Raise when the folders below change.
    private const int Revision = 1;
    private const string Tag = "[MusicBindingSetup]";
    private const string MusicPath = "Assets/Scripts/SFX/MusicSoudns/MusicLibrary.asset";
    private const string RadioPath = "Assets/Scripts/SFX/RadioSounds/RadioLibrary.asset";
    private const string ServicePath = "Assets/Prefabs/MainPrefabs/IOMainPrefab.prefab";
    private const string WellbeingFolder = "Assets/Audio/Music/Special";
    private const string BraamFolder = "Assets/Audio/SFX/Braaams";
    private const string RadioFolder = "Assets/Audio/Music/Radio";
    private const string StaticFolder = RadioFolder + "/Static";
    // Longer clips are read from the disk while they play instead of being unpacked at once.
    private const float StreamFrom = 10f;
    private const float FirstRadioVolume = 0.5f;

    // The heavy ones, for deeds a line does once in a generation; every other clip of the folder is for the rest.
    private static readonly string[] GreatBraams = { "Low Frequency Impact", "Subwoofer Impact", "Harmonic Build", "fortressbelldrone" };
    // Has its own place in AmbientLibrary.
    private const string NestSting = "Nest_Relocation";

    public static bool IsStale()
    {
        var music = AssetDatabase.LoadAssetAtPath<MusicLibrary>(MusicPath);
        var radio = AssetDatabase.LoadAssetAtPath<RadioLibrary>(RadioPath);
        return (music != null && music.BoundRevision < Revision) || (radio != null && radio.BoundRevision < Revision);
    }

    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        int added = BindTracks() + BindRadio();
        bool linked = LinkRadio();
        if (added > 0 || linked) Debug.Log($"{Tag} {added} clips bound{(linked ? ", radio library linked" : string.Empty)}");
    }

    private static int BindTracks()
    {
        var library = AssetDatabase.LoadAssetAtPath<MusicLibrary>(MusicPath);
        if (library == null)
        {
            Debug.LogError($"{Tag} no library at {MusicPath}");
            return 0;
        }

        var so = new SerializedObject(library);
        SerializedProperty tracks = so.FindProperty("tracks");
        var bound = new HashSet<(int, AudioClip)>();
        for (int i = tracks.arraySize - 1; i >= 0; i--)
        {
            SerializedProperty track = tracks.GetArrayElementAtIndex(i);
            int type = Field(track, "Type").intValue;
            var clip = Field(track, "Clip").objectReferenceValue as AudioClip;
            if (clip != null) bound.Add((type, clip));
            else if (type >= (int)MusicTrackType.Wellbeing) tracks.DeleteArrayElementAtIndex(i);
        }

        int added = 0;
        foreach (AudioClip clip in ClipsIn(WellbeingFolder)) Add(MusicTrackType.Wellbeing, clip, 0.3f, 6f, 5f);
        foreach (AudioClip clip in ClipsIn(BraamFolder))
        {
            if (clip.name == NestSting) continue;
            if (Array.IndexOf(GreatBraams, clip.name) >= 0) Add(MusicTrackType.GreatDeed, clip, 0.6f, 0.05f, 2f);
            else Add(MusicTrackType.Deed, clip, 0.45f, 0.05f, 2f);
        }
        Save(so);
        return added;

        void Add(MusicTrackType type, AudioClip clip, float volume, float fadeIn, float fadeOut)
        {
            if (!bound.Add(((int)type, clip))) return;
            SerializedProperty track = tracks.GetArrayElementAtIndex(tracks.arraySize++);
            Field(track, "Type").intValue = (int)type;
            Field(track, "Clip").objectReferenceValue = clip;
            Field(track, "Volume").floatValue = volume;
            Field(track, "Loop").boolValue = false;
            Field(track, "FadeInDuration").floatValue = fadeIn;
            Field(track, "FadeOutDuration").floatValue = fadeOut;
            added++;
        }
    }

    private static int BindRadio()
    {
        var library = AssetDatabase.LoadAssetAtPath<RadioLibrary>(RadioPath);
        if (library == null)
        {
            Debug.LogError($"{Tag} no library at {RadioPath}");
            return 0;
        }

        var so = new SerializedObject(library);
        SerializedProperty moods = so.FindProperty("moodClips");
        int added = 0;
        foreach (RadioMood mood in Enum.GetValues(typeof(RadioMood)))
        {
            SerializedProperty entry = null;
            for (int i = 0; i < moods.arraySize && entry == null; i++)
                if (Field(moods.GetArrayElementAtIndex(i), "Mood").intValue == (int)mood) entry = moods.GetArrayElementAtIndex(i);
            if (entry == null)
            {
                entry = moods.GetArrayElementAtIndex(moods.arraySize++);
                Field(entry, "Mood").intValue = (int)mood;
                Field(entry, "Songs").arraySize = 0;
            }
            SerializedProperty songs = Field(entry, "Songs");
            bool first = songs.arraySize == 0;
            added += Merge(songs, ClipsIn($"{RadioFolder}/{mood}"));
            if (first) Field(entry, "Volume").floatValue = FirstRadioVolume;
        }
        added += Merge(so.FindProperty("stationStatics"), ClipsIn(StaticFolder));
        Save(so);
        return added;
    }

    // MusicSystem of the main prefab plays both libraries.
    private static bool LinkRadio()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ServicePath);
        var system = prefab != null ? prefab.GetComponentInChildren<MusicSystem>(true) : null;
        if (system == null)
        {
            Debug.LogError($"{Tag} no MusicSystem in {ServicePath}");
            return false;
        }

        var so = new SerializedObject(system);
        SerializedProperty radio = so.FindProperty("radioLibrary");
        if (radio.objectReferenceValue != null) return false;
        radio.objectReferenceValue = AssetDatabase.LoadAssetAtPath<RadioLibrary>(RadioPath);
        if (!so.ApplyModifiedPropertiesWithoutUndo()) return false;
        PrefabUtility.SavePrefabAsset(prefab);
        return true;
    }

    private static int Merge(SerializedProperty array, List<AudioClip> clips)
    {
        var kept = new List<AudioClip>();
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue is AudioClip clip && clip != null && !kept.Contains(clip)) kept.Add(clip);

        int added = 0;
        foreach (AudioClip clip in clips)
        {
            if (kept.Contains(clip)) continue;
            kept.Add(clip);
            added++;
        }
        array.arraySize = kept.Count;
        for (int i = 0; i < kept.Count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = kept[i];
        return added;
    }

    private static List<AudioClip> ClipsIn(string folder)
    {
        var clips = new List<AudioClip>();
        if (!AssetDatabase.IsValidFolder(folder)) return clips;
        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null) continue;
            if (clip.length >= StreamFrom && Stream(path)) clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clips.Add(clip);
        }
        return clips;
    }

    private static bool Stream(string path)
    {
        if (AssetImporter.GetAtPath(path) is not AudioImporter importer) return false;
        AudioImporterSampleSettings settings = importer.defaultSampleSettings;
        if (settings.loadType != AudioClipLoadType.DecompressOnLoad) return false;
        settings.loadType = AudioClipLoadType.Streaming;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();
        return true;
    }

    private static SerializedProperty Field(SerializedProperty owner, string name) => owner.FindPropertyRelative($"<{name}>k__BackingField");

    private static void Save(SerializedObject library)
    {
        library.FindProperty("boundRevision").intValue = Revision;
        library.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(library.targetObject);
        AssetDatabase.SaveAssetIfDirty(library.targetObject);
    }
}
