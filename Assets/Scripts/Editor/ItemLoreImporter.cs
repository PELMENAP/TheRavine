using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using TheRavine.Lore;

public static class ItemLoreImporter
{
    private const string Tag = "[ItemLore]";
    private const string TargetFolder = "Assets/Resources/ItemLore";
    private const string MenuRoot = "Tools/Ravine/Items/";

    private sealed class FileReport
    {
        public string Path;
        public string Name;
        public ItemLore Lore;
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();

        public bool Valid => Lore != null && Errors.Count == 0;
        public string ItemId => Lore != null && !string.IsNullOrEmpty(Lore.itemId) ? Lore.itemId : Name;
    }

    [MenuItem(MenuRoot + "Import Item Lore")]
    public static void Import()
    {
        string folder = PickFolder("Item lore folder to import");
        if (string.IsNullOrEmpty(folder)) return;

        var reports = Scan(folder);
        if (reports.Count == 0) return;
        Print(reports);

        var valid = new List<FileReport>();
        var existing = new List<string>();
        for (int i = 0; i < reports.Count; i++)
        {
            if (!reports[i].Valid) continue;
            valid.Add(reports[i]);
            if (File.Exists(TargetPath(reports[i].Lore.itemId))) existing.Add(reports[i].Lore.itemId);
        }

        int skipped = reports.Count - valid.Count;
        if (valid.Count == 0)
        {
            Debug.LogError($"{Tag} nothing imported: {skipped} of {reports.Count} files have errors");
            return;
        }

        bool overwrite = true;
        if (existing.Count > 0)
        {
            int choice = EditorUtility.DisplayDialogComplex(
                "Import Item Lore",
                "These items already have lore and would be overwritten:\n\n" + string.Join("\n", existing),
                "Overwrite",
                "Cancel",
                "Keep existing");
            if (choice == 1)
            {
                Debug.Log($"{Tag} import cancelled, nothing written");
                return;
            }
            overwrite = choice == 0;
        }

        Directory.CreateDirectory(TargetFolder);
        int written = 0;
        for (int i = 0; i < valid.Count; i++)
        {
            var lore = valid[i].Lore;
            if (!overwrite && existing.Contains(lore.itemId)) continue;

            string target = TargetPath(lore.itemId);
            if (!IsInsideTarget(target))
            {
                Debug.LogError($"{Tag} {valid[i].Name}: target path leaves {TargetFolder}, skipped");
                continue;
            }

            AtomicFile.WriteAllBytes(target, new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(lore, true)));
            written++;
        }

        AssetDatabase.Refresh();
        Debug.Log($"{Tag} imported {written} of {reports.Count} files into {TargetFolder}, {skipped} rejected, {existing.Count} already existed ({(overwrite ? "overwritten" : "kept")})");
    }

    [MenuItem(MenuRoot + "Validate Item Lore Folder (Dry Run)")]
    public static void DryRun()
    {
        string folder = PickFolder("Item lore folder to check (nothing is written)");
        if (string.IsNullOrEmpty(folder)) return;

        var reports = Scan(folder);
        if (reports.Count == 0) return;
        Print(reports);

        var table = new StringBuilder();
        table.AppendLine($"{Tag} dry run of {folder}: nothing written");
        table.AppendLine("item id | errors | warnings | first error");
        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            table.AppendLine($"{r.ItemId} | {r.Errors.Count} | {r.Warnings.Count} | {(r.Errors.Count > 0 ? r.Errors[0] : "-")}");
        }
        Debug.Log(table.ToString());
    }

    [MenuItem(MenuRoot + "Check Item Lore Coverage")]
    public static void CheckCoverage()
    {
        var items = ItemPipelineValidator.LoadAll<InventoryItemInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        for (int i = 0; i < items.Length; i++)
        {
            string id = items[i].id;
            if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
            if (!LoreVocabulary.IsPlainId(id) || !File.Exists(TargetPath(id))) missing.Add(id);
        }
        missing.Sort(StringComparer.Ordinal);

        var summary = new StringBuilder();
        summary.AppendLine($"{Tag} coverage: {seen.Count - missing.Count} of {seen.Count} items have a lore file in {TargetFolder}");
        if (missing.Count > 0)
        {
            summary.AppendLine($"without lore ({missing.Count}):");
            for (int i = 0; i < missing.Count; i++) summary.AppendLine(missing[i]);
        }
        Debug.Log(summary.ToString());
    }

    private static string PickFolder(string title)
    {
        return EditorUtility.OpenFolderPanel(title, string.Empty, string.Empty);
    }

    private static string TargetPath(string itemId)
    {
        return TargetFolder + "/" + itemId + ".json";
    }

    private static bool IsInsideTarget(string path)
    {
        string root = Path.GetFullPath(TargetFolder) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal);
    }

    private static List<FileReport> Scan(string folder)
    {
        var reports = new List<FileReport>();
        string[] files = Directory.GetFiles(folder, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0)
        {
            Debug.LogWarning($"{Tag} no .json files in {folder}");
            return reports;
        }

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++)
        {
            var report = new FileReport { Path = files[i], Name = Path.GetFileName(files[i]) };
            reports.Add(report);

            if (!AtomicFile.TryReadAllBytes(files[i], ItemLoreRepository.MaxJsonChars, out byte[] bytes))
            {
                report.Errors.Add($"file | - | - | cannot be read or is larger than {ItemLoreRepository.MaxJsonChars} bytes");
                continue;
            }

            ItemLore lore;
            try
            {
                lore = JsonUtility.FromJson<ItemLore>(Encoding.UTF8.GetString(bytes));
            }
            catch (ArgumentException)
            {
                report.Errors.Add("file | - | - | not valid json");
                continue;
            }

            report.Lore = lore;
            ItemLoreValidator.Validate(lore, report.Errors, report.Warnings);
            if (lore == null) continue;

            if (!LoreVocabulary.IsPlainId(lore.itemId))
            {
                report.Errors.Add($"item | - | {lore.itemId} | itemId does not match [A-Za-z0-9_-]+");
            }
            else if (ids.TryGetValue(lore.itemId, out string firstFile))
            {
                report.Errors.Add($"item | - | {lore.itemId} | same itemId as {firstFile} in this folder");
            }
            else
            {
                ids[lore.itemId] = report.Name;
                if (!string.Equals(Path.GetFileNameWithoutExtension(files[i]), lore.itemId, StringComparison.Ordinal))
                    report.Warnings.Add($"item | - | {lore.itemId} | file name differs from itemId");
            }
        }
        return reports;
    }

    private static void Print(List<FileReport> reports)
    {
        int errors = 0, warnings = 0, valid = 0;
        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            for (int e = 0; e < r.Errors.Count; e++) Debug.LogError($"{Tag} {r.Name}: {r.Errors[e]}");
            for (int w = 0; w < r.Warnings.Count; w++) Debug.LogWarning($"{Tag} {r.Name}: {r.Warnings[w]}");
            errors += r.Errors.Count;
            warnings += r.Warnings.Count;
            if (r.Valid) valid++;
        }
        Debug.Log($"{Tag} {reports.Count} files, {valid} valid, {errors} errors, {warnings} warnings");
    }
}
