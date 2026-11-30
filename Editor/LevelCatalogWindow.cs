using System;
using System.Collections.Generic;
using System.Linq;
using BaseUnity.Levels;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace BaseUnity.Levels.EditorTools
{
    [CustomEditor(typeof(LevelCatalog))]
    internal sealed class LevelCatalogInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var catalog = (LevelCatalog)target;
            EditorGUILayout.LabelField("Levels", (catalog.levels?.Length ?? 0).ToString());
            if (GUILayout.Button("Edit Level Catalog")) LevelCatalogWindow.Open(catalog);
        }
    }

    public sealed class LevelCatalogWindow : EditorWindow
    {
        [SerializeField] private LevelCatalog catalog;
        private SerializedObject data;
        private ReorderableList list;
        private Vector2 scroll;
        private readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        private static readonly string[] Headers = { "ID", "Targets", "Seconds", "Energy", "Every win", "First win bonus", "Loss" };
        private static readonly float[] Widths = { .19f, .08f, .08f, .07f, .19f, .20f, .19f };

        [MenuItem("Tools/BaseUnity/Edit Level Catalog")]
        private static void ShowWindow() => Open(Selection.activeObject as LevelCatalog);

        internal static void Open(LevelCatalog selected)
        {
            var window = GetWindow<LevelCatalogWindow>("Level Catalog");
            if (selected) window.Bind(selected);
            window.Show();
        }

        private void OnEnable() { Undo.undoRedoPerformed += Repaint; }
        private void OnDisable() { Undo.undoRedoPerformed -= Repaint; data?.Dispose(); data = null; list = null; }

        private void Bind(LevelCatalog asset)
        {
            catalog = asset;
            data?.Dispose();
            data = null;
            list = null;
            if (!catalog) return;
            data = new SerializedObject(catalog);
            var rows = data.FindProperty("levels");
            list = new ReorderableList(data, rows, true, true, true, true);
            list.drawHeaderCallback = rect =>
            {
                rect.xMin += 14;
                for (int i = 0; i < Headers.Length; i++) EditorGUI.LabelField(Cell(rect, i), Headers[i], EditorStyles.boldLabel);
            };
            list.drawElementCallback = DrawRow;
            list.onAddCallback = _ => Insert(-1);
            list.onCanRemoveCallback = l => l.count > 1 && l.index >= 0;
            list.onRemoveCallback = l =>
            {
                string id = rows.GetArrayElementAtIndex(l.index).FindPropertyRelative("id").stringValue;
                if (EditorUtility.DisplayDialog("Remove level?", $"Saves pointing to '{id}' will need a replacement mapping.", "Remove", "Cancel"))
                    ReorderableList.defaultBehaviours.DoRemoveButton(l);
            };
        }

        private static Rect Cell(Rect row, int column)
        {
            float left = row.x;
            for (int i = 0; i < column; i++) left += row.width * Widths[i];
            return new Rect(left, row.y + 1, row.width * Widths[column] - 5, EditorGUIUtility.singleLineHeight);
        }

        private void DrawRow(Rect rect, int index, bool active, bool focused)
        {
            var row = list.serializedProperty.GetArrayElementAtIndex(index);
            var id = row.FindPropertyRelative("id");
            string old = id.stringValue;
            Rect idRect = Cell(rect, 0);
            if (duplicates.Contains(old)) EditorGUI.DrawRect(idRect, new Color(.85f, .2f, .12f, .5f));
            string edited = EditorGUI.DelayedTextField(idRect, old);
            if (edited != old && (string.IsNullOrEmpty(old) || EditorUtility.DisplayDialog("Change saved level ID?",
                $"Players whose save points to '{old}' will need a migration to '{edited}'. Change the ID?", "Change ID", "Keep ID")))
                id.stringValue = edited;
            var targets = row.FindPropertyRelative("targets");
            targets.intValue = EditorGUI.IntField(Cell(rect, 1), targets.intValue);
            var seconds = row.FindPropertyRelative("seconds");
            seconds.floatValue = EditorGUI.FloatField(Cell(rect, 2), seconds.floatValue);
            var energy = row.FindPropertyRelative("energyCost");
            energy.intValue = EditorGUI.IntField(Cell(rect, 3), energy.intValue);
            DrawRewards(Cell(rect, 4), row.FindPropertyRelative("winRewards"));
            DrawRewards(Cell(rect, 5), row.FindPropertyRelative("firstWinBonus"));
            DrawRewards(Cell(rect, 6), row.FindPropertyRelative("loseRewards"));
        }

        private static void DrawRewards(Rect rect, SerializedProperty rewards)
        {
            var parts = new List<string>();
            for (int i = 0; i < rewards.arraySize; i++)
            {
                var item = rewards.GetArrayElementAtIndex(i);
                parts.Add(item.FindPropertyRelative("amount").longValue + " " + item.FindPropertyRelative("id").stringValue);
            }
            string text = parts.Count == 0 ? "—" : string.Join(", ", parts);
            EditorGUI.LabelField(rect, new GUIContent(text, text));
        }

        private void Insert(int source)
        {
            data.ApplyModifiedProperties();
            var rows = new List<LevelDefinition>(catalog.levels ?? Array.Empty<LevelDefinition>());
            var entry = source < 0 ? new LevelDefinition() :
                JsonUtility.FromJson<LevelDefinition>(JsonUtility.ToJson(rows[source]));
            var ids = new HashSet<string>(rows.Where(row => row != null).Select(row => row.id), StringComparer.Ordinal);
            int number = rows.Count + 1;
            do { entry.id = "level_" + number++; } while (ids.Contains(entry.id));
            entry.legacyLevel = 0;
            int index = source < 0 ? rows.Count : source + 1;
            rows.Insert(index, entry);
            Undo.RecordObject(catalog, "Insert level");
            catalog.levels = rows.ToArray();
            EditorUtility.SetDirty(catalog);
            data.Update();
            list.index = index;
        }

        private void OnGUI()
        {
            var selected = (LevelCatalog)EditorGUILayout.ObjectField("Catalog", catalog, typeof(LevelCatalog), false);
            if (selected != catalog || (selected && data == null)) Bind(selected);
            if (!catalog || list == null) return;
            data.Update();
            duplicates.Clear();
            var rows = list.serializedProperty;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.arraySize; i++)
            {
                string id = rows.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue;
                if (!seen.Add(id)) duplicates.Add(id);
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.BeginVertical(GUILayout.MinWidth(740));
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !AssetDatabase.IsOpenForEdit(catalog)))
            {
                list.DoLayoutList();
                if (list.index >= 0 && list.index < rows.arraySize)
                {
                    var row = rows.GetArrayElementAtIndex(list.index);
                    EditorGUILayout.LabelField("Level " + (list.index + 1), EditorStyles.boldLabel);
                    if (GUILayout.Button("Duplicate selected level", GUILayout.Width(180))) Insert(list.index);
                    else
                    {
                        EditorGUILayout.PropertyField(row.FindPropertyRelative("legacyLevel"));
                        EditorGUILayout.PropertyField(row.FindPropertyRelative("winRewards"), new GUIContent("Every win"), true);
                        EditorGUILayout.PropertyField(row.FindPropertyRelative("firstWinBonus"), true);
                        EditorGUILayout.PropertyField(row.FindPropertyRelative("loseRewards"), true);
                    }
                }
            }
            data.ApplyModifiedProperties();
            if (duplicates.Count > 0)
            {
                var conflicts = catalog.levels.Select((level, i) => new { level, number = i + 1 })
                    .Where(row => row.level != null && duplicates.Contains(row.level.id))
                    .Select(row => $"#{row.number} ({row.level.id})");
                EditorGUILayout.HelpBox("Duplicate IDs on rows " + string.Join(", ", conflicts), MessageType.Error);
            }
            try { catalog.Validate(); }
            catch (ArgumentException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }
    }
}
