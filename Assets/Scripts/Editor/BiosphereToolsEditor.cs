using UnityEditor;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

[CustomEditor(typeof(BiosphereTools))]
public sealed class BiosphereToolsEditor : Editor
{
    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        var tools = (BiosphereTools)target;
        var system = tools.Source;
        if (system == null)
        {
            EditorGUILayout.HelpBox("Биосфера не создана: включите biosphereEnabled в SimulationRules и запустите игру.", MessageType.Info);
            return;
        }

        int defined = system.SpeciesDefined;
        var names = new string[defined];
        for (int k = 0; k < defined; k++) names[k] = system.SpeciesName(k);
        tools.species = Mathf.Clamp(EditorGUILayout.Popup("Вид", tools.species, names), 0, defined - 1);
        tools.count = Mathf.Max(1, EditorGUILayout.IntField("Клеток за раз", tools.count));
        tools.radius = Mathf.Max(0.5f, EditorGUILayout.FloatField("Радиус, ед.", tools.radius));
        tools.energy = Mathf.Max(0f, EditorGUILayout.FloatField("Энергия (0 = как у основателя)", tools.energy));

        EditorGUILayout.Space();
        if (GUILayout.Button("Посеять выбранный вид в центре кадра")) tools.SeedSelected();
        if (GUILayout.Button("Посеять каждый вид в центре кадра")) tools.SeedEach();
        if (GUILayout.Button("Убить выбранный вид")) tools.KillSelected();
        if (GUILayout.Button("Убить все клетки")) tools.KillAll();
        if (GUILayout.Button("Подсев сейчас: по клетке в каждый чанк")) tools.ForceReseed();
        if (GUILayout.Button("Вывести статистику в консоль")) tools.LogStats();

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Чанков", system.ChunkCount.ToString());
        EditorGUILayout.LabelField("Клеток", system.CellCount.ToString());
        EditorGUILayout.LabelField("Видов живо", system.SpeciesAlive + " / " + defined);
        for (int k = 0; k < defined; k++) EditorGUILayout.LabelField("  " + names[k], system.SpeciesCells(k).ToString());
    }
}
