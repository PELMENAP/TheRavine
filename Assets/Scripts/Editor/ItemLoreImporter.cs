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
    private const string GroupFolder = TargetFolder + "/groups";
    private const string IndexTarget = TargetFolder + "/meta/index.json";
    private const string IndexFile = "index.json";
    private const string GroupSubfolder = "groups";
    private const string MenuRoot = "Tools/TheRavine/Validation/";
    private const int CoverageCache = 4096;

    private enum Kind
    {
        Item,
        Group,
        Index
    }

    private sealed class FileReport
    {
        public string Path;
        public string Name;
        public Kind Kind;
        public ItemLore Lore;
        public LoreIndex Index;
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();

        public bool Valid => (Lore != null || Index != null) && Errors.Count == 0;

        public string Id
        {
            get
            {
                if (Kind == Kind.Index) return "index";
                return Lore != null && !string.IsNullOrEmpty(Lore.itemId) ? Lore.itemId : Name;
            }
        }
    }

    [MenuItem("Tools/TheRavine/Setup/Import Item Lore")]
    public static void Import()
    {
        string folder = PickFolder("Lore folder to import: items, groups/ and index.json");
        if (string.IsNullOrEmpty(folder)) return;

        var reports = Scan(folder);
        if (reports.Count == 0) return;
        Print(reports);

        var valid = new List<FileReport>();
        for (int i = 0; i < reports.Count; i++)
            if (reports[i].Valid) valid.Add(reports[i]);

        int rejected = reports.Count - valid.Count;
        if (valid.Count == 0)
        {
            Debug.LogError($"{Tag} nothing imported: {rejected} of {reports.Count} files have errors");
            return;
        }

        var existing = new List<string>();
        LoreIndex merged = null;
        for (int i = 0; i < valid.Count; i++)
        {
            var r = valid[i];
            if (r.Kind == Kind.Index)
            {
                if (!TryMergeIndex(r.Index, out merged, existing)) return;
            }
            else if (File.Exists(TargetPath(r))) existing.Add($"{r.Kind.ToString().ToLowerInvariant()} {r.Lore.itemId}");
        }

        bool overwrite = true;
        if (existing.Count > 0)
        {
            int choice = EditorUtility.DisplayDialogComplex(
                "Import Item Lore",
                "These entries already exist and would be overwritten:\n\n" + string.Join("\n", existing),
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

        int written = 0;
        for (int i = 0; i < valid.Count; i++)
        {
            var r = valid[i];
            string target = r.Kind == Kind.Index ? IndexTarget : TargetPath(r);
            if (!overwrite && File.Exists(target) && r.Kind != Kind.Index) continue;
            if (r.Kind == Kind.Index && !overwrite) merged = KeepExistingEntries(r.Index);

            if (!IsInsideTarget(target))
            {
                Debug.LogError($"{Tag} {r.Name}: target path leaves {TargetFolder}, skipped");
                continue;
            }

            string json = r.Kind == Kind.Index ? JsonUtility.ToJson(merged, true) : JsonUtility.ToJson(r.Lore, true);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            AtomicFile.WriteAllBytes(target, new UTF8Encoding(false).GetBytes(json));
            written++;
        }

        AssetDatabase.Refresh();
        Debug.Log($"{Tag} imported {written} of {reports.Count} files into {TargetFolder}, {rejected} rejected, {existing.Count} already existed ({(overwrite ? "overwritten" : "kept")})");
    }

    [MenuItem(MenuRoot + "Validate Item Lore Folder (Dry Run)")]
    public static void DryRun()
    {
        string folder = PickFolder("Lore folder to check (nothing is written)");
        if (string.IsNullOrEmpty(folder)) return;

        var reports = Scan(folder);
        if (reports.Count == 0) return;
        Print(reports);

        var table = new StringBuilder();
        table.AppendLine($"{Tag} dry run of {folder}: nothing written");
        table.AppendLine("kind | id | errors | warnings | first error");
        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            table.AppendLine($"{r.Kind.ToString().ToLowerInvariant()} | {r.Id} | {r.Errors.Count} | {r.Warnings.Count} | {(r.Errors.Count > 0 ? r.Errors[0] : "-")}");
        }
        Debug.Log(table.ToString());
    }

    [MenuItem(MenuRoot + "Check Item Lore Coverage")]
    public static void CheckCoverage()
    {
        var repository = new ItemLoreRepository(new ResourcesLoreSource(), CoverageCache);
        var items = ItemPipelineValidator.LoadAll<InventoryItemInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var own = new List<string>();
        var inherited = new List<string>();
        var missing = new List<string>();
        var problems = new List<string>();
        var errors = new List<string>();

        for (int i = 0; i < items.Length; i++)
        {
            string id = items[i].id;
            if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;

            if (!LoreVocabulary.IsPlainId(id) || !repository.TryGet(id, out var lore))
            {
                missing.Add(id);
                continue;
            }

            bool hasOwn = File.Exists(TargetPath(Kind.Item, id));
            (hasOwn ? own : inherited).Add(id);

            errors.Clear();
            ItemLoreValidator.CheckNameLeaks(lore, errors);
            for (int e = 0; e < errors.Count; e++) problems.Add($"{id}: {errors[e]}");
        }

        foreach (var entry in repository.Entries)
        {
            if (!seen.Contains(entry.itemId)) problems.Add($"index entry {entry.itemId}: no such item");
            if (!string.IsNullOrEmpty(entry.species) && !repository.TryGetGroup(entry.species, out _)) problems.Add($"index entry {entry.itemId}: species group {entry.species} has no valid file");
            if (!string.IsNullOrEmpty(entry.genus) && !repository.TryGetGroup(entry.genus, out _)) problems.Add($"index entry {entry.itemId}: genus group {entry.genus} has no valid file");
        }

        own.Sort(StringComparer.Ordinal);
        inherited.Sort(StringComparer.Ordinal);
        missing.Sort(StringComparer.Ordinal);

        var summary = new StringBuilder();
        summary.AppendLine($"{Tag} coverage of {seen.Count} items: {own.Count} own lore, {inherited.Count} from groups only, {missing.Count} without lore");
        AppendList(summary, "from groups only", inherited);
        AppendList(summary, "without lore", missing);
        AppendList(summary, "problems", problems);
        Debug.Log(summary.ToString());
    }

    private static void AppendList(StringBuilder sb, string title, List<string> lines)
    {
        if (lines.Count == 0) return;
        sb.AppendLine($"{title} ({lines.Count}):");
        for (int i = 0; i < lines.Count; i++) sb.AppendLine(lines[i]);
    }

    private static string PickFolder(string title)
    {
        return EditorUtility.OpenFolderPanel(title, string.Empty, string.Empty);
    }

    private static string TargetPath(FileReport report)
    {
        return TargetPath(report.Kind, report.Lore.itemId);
    }

    private static string TargetPath(Kind kind, string id)
    {
        return (kind == Kind.Group ? GroupFolder : TargetFolder) + "/" + id + ".json";
    }

    private static bool IsInsideTarget(string path)
    {
        string root = Path.GetFullPath(TargetFolder) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal);
    }

    private static bool TryReadExistingIndex(out LoreIndex existing)
    {
        existing = null;
        if (!File.Exists(IndexTarget)) return true;

        if (!AtomicFile.TryReadAllBytes(IndexTarget, ItemLoreRepository.MaxJsonChars, out byte[] bytes))
        {
            Debug.LogError($"{Tag} existing {IndexTarget} cannot be read, import stopped");
            return false;
        }

        try
        {
            existing = JsonUtility.FromJson<LoreIndex>(Encoding.UTF8.GetString(bytes));
        }
        catch (ArgumentException)
        {
            Debug.LogError($"{Tag} existing {IndexTarget} is not valid json, import stopped");
            return false;
        }
        return true;
    }

    private static bool TryMergeIndex(LoreIndex incoming, out LoreIndex merged, List<string> replaced)
    {
        merged = null;
        if (!TryReadExistingIndex(out var existing)) return false;

        var byId = new SortedDictionary<string, LoreIndexEntry>(StringComparer.Ordinal);
        if (existing != null && existing.items != null)
            for (int i = 0; i < existing.items.Length; i++)
                if (existing.items[i] != null && !string.IsNullOrEmpty(existing.items[i].itemId)) byId[existing.items[i].itemId] = existing.items[i];

        for (int i = 0; i < incoming.items.Length; i++)
        {
            var entry = incoming.items[i];
            if (byId.ContainsKey(entry.itemId)) replaced.Add("index entry " + entry.itemId);
            byId[entry.itemId] = entry;
        }

        merged = new LoreIndex { items = new LoreIndexEntry[byId.Count] };
        byId.Values.CopyTo(merged.items, 0);
        return true;
    }

    private static LoreIndex KeepExistingEntries(LoreIndex incoming)
    {
        TryReadExistingIndex(out var existing);
        var byId = new SortedDictionary<string, LoreIndexEntry>(StringComparer.Ordinal);
        if (existing != null && existing.items != null)
            for (int i = 0; i < existing.items.Length; i++)
                if (existing.items[i] != null && !string.IsNullOrEmpty(existing.items[i].itemId)) byId[existing.items[i].itemId] = existing.items[i];
        for (int i = 0; i < incoming.items.Length; i++)
            byId.TryAdd(incoming.items[i].itemId, incoming.items[i]);

        var result = new LoreIndex { items = new LoreIndexEntry[byId.Count] };
        byId.Values.CopyTo(result.items, 0);
        return result;
    }

    private static List<FileReport> Scan(string folder)
    {
        var reports = new List<FileReport>();
        var files = new List<(string path, Kind kind)>();

        string[] top = Directory.GetFiles(folder, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(top, StringComparer.Ordinal);
        for (int i = 0; i < top.Length; i++)
            files.Add((top[i], string.Equals(Path.GetFileName(top[i]), IndexFile, StringComparison.Ordinal) ? Kind.Index : Kind.Item));

        string groups = Path.Combine(folder, GroupSubfolder);
        if (Directory.Exists(groups))
        {
            string[] inGroups = Directory.GetFiles(groups, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(inGroups, StringComparer.Ordinal);
            for (int i = 0; i < inGroups.Length; i++) files.Add((inGroups[i], Kind.Group));
        }

        if (files.Count == 0)
        {
            Debug.LogWarning($"{Tag} no .json files in {folder}");
            return reports;
        }

        var ids = new Dictionary<(Kind, string), string>();
        for (int i = 0; i < files.Count; i++)
        {
            var report = new FileReport { Path = files[i].path, Name = Path.GetFileName(files[i].path), Kind = files[i].kind };
            if (report.Kind == Kind.Group) report.Name = GroupSubfolder + "/" + report.Name;
            reports.Add(report);

            if (!AtomicFile.TryReadAllBytes(report.Path, ItemLoreRepository.MaxJsonChars, out byte[] bytes))
            {
                report.Errors.Add($"file | - | - | cannot be read or is larger than {ItemLoreRepository.MaxJsonChars} bytes");
                continue;
            }

            string text = Encoding.UTF8.GetString(bytes);
            if (report.Kind == Kind.Index) ReadIndex(report, text);
            else ReadLore(report, text, ids);
        }

        CheckGroupReferences(reports);
        return reports;
    }

    private static void ReadIndex(FileReport report, string text)
    {
        try
        {
            report.Index = JsonUtility.FromJson<LoreIndex>(text);
        }
        catch (ArgumentException)
        {
            report.Errors.Add("file | - | - | not valid json");
            return;
        }
        ItemLoreValidator.ValidateIndex(report.Index, report.Errors);
    }

    private static void ReadLore(FileReport report, string text, Dictionary<(Kind, string), string> ids)
    {
        ItemLore lore;
        try
        {
            lore = JsonUtility.FromJson<ItemLore>(text);
        }
        catch (ArgumentException)
        {
            report.Errors.Add("file | - | - | not valid json");
            return;
        }

        report.Lore = lore;
        ItemLoreValidator.Validate(lore, report.Errors, report.Warnings);
        if (lore == null) return;

        if (!LoreVocabulary.IsPlainId(lore.itemId))
        {
            report.Errors.Add($"item | - | {lore.itemId} | itemId does not match [A-Za-z0-9_-]+");
            return;
        }

        var key = (report.Kind, lore.itemId);
        if (ids.TryGetValue(key, out string firstFile))
        {
            report.Errors.Add($"item | - | {lore.itemId} | same id as {firstFile} in this folder");
            return;
        }

        ids[key] = report.Name;
        if (!string.Equals(Path.GetFileNameWithoutExtension(report.Path), lore.itemId, StringComparison.Ordinal))
            report.Warnings.Add($"item | - | {lore.itemId} | file name differs from the id");
    }

    private static void CheckGroupReferences(List<FileReport> reports)
    {
        var inBatch = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < reports.Count; i++)
            if (reports[i].Kind == Kind.Group && reports[i].Valid) inBatch.Add(reports[i].Lore.itemId);

        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            if (r.Kind != Kind.Index || !r.Valid) continue;
            for (int e = 0; e < r.Index.items.Length; e++)
            {
                var entry = r.Index.items[e];
                WarnMissingGroup(r, entry, entry.species, inBatch);
                WarnMissingGroup(r, entry, entry.genus, inBatch);
            }
        }
    }

    private static void WarnMissingGroup(FileReport report, LoreIndexEntry entry, string group, HashSet<string> inBatch)
    {
        if (string.IsNullOrEmpty(group) || inBatch.Contains(group)) return;
        if (File.Exists(TargetPath(Kind.Group, group))) return;
        report.Warnings.Add($"{entry.itemId} | index | {group} | group has no file in this folder or in {GroupFolder}");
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
