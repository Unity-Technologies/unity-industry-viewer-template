using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Unity.Industry.Viewer.Streaming.Editor
{
    public enum StreamToolPlacement
    {
        // Listed in the "more tools" submenu (SubTool.prefab). Touches no scene.
        Submenu,
        // A button of its own in the streaming toolbar (both Streaming scenes).
        Toolbar
    }

    // Creates a new streaming tool: assembly, controller and UI scripts, panel UXML/USS, prefab,
    // string table, StreamingToolAsset, and its registration in the submenu or the toolbar.
    //
    // It runs in two phases because the prefab needs the new script types, which only exist after
    // Unity compiles them: Create() writes the text files and stores a pending job in SessionState;
    // after the domain reload, ResumePendingJob() creates the Unity assets and registers the tool.
    //
    // Callable from code, e.g. through the unity CLI:
    //   script eval 'return Unity.Industry.Viewer.Streaming.Editor.NewStreamToolCreator.Create("Ruler");'
    //   (wait for the compile), then: script eval 'return Unity.Industry.Viewer.Streaming.Editor.NewStreamToolCreator.ResumePendingJob();'
    public static class NewStreamToolCreator
    {
        public const string ToolsRoot = "Assets/Streaming Tool";
        public const string SubmenuPrefabPath = "Assets/Features/Streaming/SubTool.prefab";
        public static readonly string[] ToolbarScenePaths =
        {
            "Assets/Scenes/Streaming.unity",
            "Assets/Scenes/Streaming VR.unity"
        };

        const string k_PendingJobKey = "IVT.NewStreamToolCreator.PendingJob";
        const string k_LogPrefix = "[New Stream Tool] ";
        const string k_ToolNameKey = "ToolName";

        [Serializable]
        class Job
        {
            public string displayName;
            public string identifier;
            public StreamToolPlacement placement;
            public string iconPath;
            public bool resizablePanel;

            public string Folder => $"{ToolsRoot}/{displayName} Tool";
            public string AssemblyName => $"Unity.Industry.Viewer.Streaming.{identifier}";
            public string ControllerClass => $"{identifier}ToolController";
            public string UIControllerClass => $"{identifier}ToolUIController";
            public string PanelPath => $"{Folder}/UI/{displayName} Panel.uxml";
            public string StylePath => $"{Folder}/UI/{displayName} Style.uss";
            public string PrefabPath => $"{Folder}/{displayName} Controller.prefab";
            public string ToolAssetPath => $"{Folder}/{displayName} Tool.asset";
            public string TableName => $"{displayName} Tool";
        }

        // Phase 1. Returns a summary; throws on invalid input before writing anything.
        public static string Create(string toolName, StreamToolPlacement placement = StreamToolPlacement.Submenu,
            Texture2D icon = null, bool resizablePanel = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play mode before creating a tool.");
            if (HasPendingJob)
                throw new InvalidOperationException("Another tool is still being created. Wait for it to finish (see the Console).");

            var displayName = NormalizeDisplayName(toolName);
            var job = new Job
            {
                displayName = displayName,
                identifier = displayName.Replace(" ", string.Empty),
                placement = placement,
                iconPath = icon != null ? AssetDatabase.GetAssetPath(icon) : string.Empty,
                resizablePanel = resizablePanel
            };

            if (AssetDatabase.IsValidFolder(job.Folder) || Directory.Exists(job.Folder))
                throw new InvalidOperationException($"'{job.Folder}' already exists. Pick another name or delete that folder.");
            if (CompilationPipeline.GetAssemblies().Any(a => a.name == job.AssemblyName))
                throw new InvalidOperationException($"An assembly named '{job.AssemblyName}' already exists.");
            if (placement == StreamToolPlacement.Toolbar)
                ThrowIfToolbarScenesDirty();

            Directory.CreateDirectory($"{job.Folder}/Scripts");
            Directory.CreateDirectory($"{job.Folder}/UI");
            Directory.CreateDirectory($"{job.Folder}/Localization");
            File.WriteAllText($"{job.Folder}/{job.AssemblyName}.asmdef", AsmdefText(job));
            File.WriteAllText($"{job.Folder}/Scripts/{job.ControllerClass}.cs", ControllerText(job));
            File.WriteAllText($"{job.Folder}/Scripts/{job.UIControllerClass}.cs", UIControllerText(job));
            File.WriteAllText(job.PanelPath, PanelText(job));
            File.WriteAllText(job.StylePath, StyleText(job));

            SessionState.SetString(k_PendingJobKey, JsonUtility.ToJson(job));
            AssetDatabase.Refresh();
            CompilationPipeline.RequestScriptCompilation();

            var summary = $"Wrote the scripts and UI for '{displayName}' in '{job.Folder}'. After Unity compiles them, " +
                          $"the prefab, string table and tool asset are created and the tool is added to the {placement.ToString().ToLowerInvariant()}.";
            Debug.Log(k_LogPrefix + summary);
            return summary;
        }

        // "ruler tool" -> "Ruler", "laser pointer" -> "Laser Pointer".
        public static string NormalizeDisplayName(string toolName)
        {
            var name = Regex.Replace((toolName ?? string.Empty).Trim(), @"\s+", " ");
            name = Regex.Replace(name, @"\s*tool$", string.Empty, RegexOptions.IgnoreCase);
            if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9 ]*$"))
                throw new ArgumentException("Use letters, digits and spaces only, starting with a letter (for example \"Ruler\").");
            return string.Join(" ", name.Split(' ').Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
        }

        [InitializeOnLoadMethod]
        static void OnEditorLoaded()
        {
            if (HasPendingJob)
                EditorApplication.delayCall += ResumeWhenIdle;
        }

        // True between Create() and the end of phase 2.
        public static bool HasPendingJob => !string.IsNullOrEmpty(SessionState.GetString(k_PendingJobKey, string.Empty));

        static void ResumeWhenIdle()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                EditorApplication.delayCall += ResumeWhenIdle;
            else
                ResumePendingJob();
        }

        // Phase 2: runs by itself after the domain reload that compiled the new scripts. A background
        // Editor may not tick, so scripts driving the Editor (e.g. the unity CLI) can call this directly
        // once compilation has finished. Returns what happened.
        public static string ResumePendingJob()
        {
            if (!HasPendingJob)
                return "No tool is waiting to be created.";
            var job = JsonUtility.FromJson<Job>(SessionState.GetString(k_PendingJobKey, string.Empty));

            var controllerType = Type.GetType($"{job.AssemblyName}.{job.ControllerClass}, {job.AssemblyName}");
            var uiControllerType = Type.GetType($"{job.AssemblyName}.{job.UIControllerClass}, {job.AssemblyName}");
            if (controllerType == null || uiControllerType == null)
            {
                if (!AssetDatabase.IsValidFolder(job.Folder))
                {
                    SessionState.EraseString(k_PendingJobKey);
                    return Warn($"'{job.Folder}' no longer exists; cancelled creating '{job.displayName}'.");
                }
                // Compile errors stop the reload, so this normally means the scripts did not compile.
                // The job stays pending and resumes after the next successful compile.
                return Error($"The scripts in '{job.Folder}/Scripts' have not compiled yet. Fix the compile errors " +
                             "in the Console; creation continues after the next successful compile.");
            }

            SessionState.EraseString(k_PendingJobKey);
            var created = new List<string>();
            try
            {
                var prefab = CreatePrefab(job, controllerType, uiControllerType);
                created.Add(job.PrefabPath);

                var (tableReference, entryId) = CreateStringTable(job);
                created.Add($"{job.Folder}/Localization");

                var toolAsset = CreateToolAsset(job, prefab, tableReference, entryId);
                created.Add(job.ToolAssetPath);

                var registeredIn = job.placement == StreamToolPlacement.Toolbar
                    ? RegisterInToolbar(toolAsset)
                    : RegisterInSubmenu(toolAsset);

                AssetDatabase.SaveAssets();
                EditorGUIUtility.PingObject(toolAsset);
                var message = $"Created '{job.displayName}' in '{job.Folder}' and added it to: {string.Join(", ", registeredIn)}. " +
                              $"Implement the tool in {job.ControllerClass}.cs (logic) and {job.UIControllerClass}.cs + " +
                              $"'{Path.GetFileName(job.PanelPath)}' (UI).";
                Debug.Log(k_LogPrefix + message);
                return message;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return Error($"Failed to finish creating '{job.displayName}': {e.Message}\n" +
                             $"The tool is NOT registered. Already created: {job.Folder} (scripts, UI)" +
                             (created.Count > 0 ? ", " + string.Join(", ", created) : string.Empty) +
                             $". Delete '{job.Folder}' and try again.");
            }
        }

        static string Warn(string message)
        {
            Debug.LogWarning(k_LogPrefix + message);
            return message;
        }

        static string Error(string message)
        {
            Debug.LogError(k_LogPrefix + message);
            return message;
        }

        static GameObject CreatePrefab(Job job, Type controllerType, Type uiControllerType)
        {
            var go = new GameObject($"{job.displayName} Controller");
            try
            {
                go.AddComponent(controllerType);
                var ui = go.AddComponent(uiControllerType);
                var serializedUI = new SerializedObject(ui);
                serializedUI.FindProperty("m_toolUIAsset").objectReferenceValue = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(job.PanelPath);
                serializedUI.FindProperty("m_StyleSheet").objectReferenceValue = AssetDatabase.LoadAssetAtPath<StyleSheet>(job.StylePath);
                serializedUI.ApplyModifiedPropertiesWithoutUndo();
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, job.PrefabPath, out var success);
                if (!success)
                    throw new InvalidOperationException($"Could not save '{job.PrefabPath}'.");
                return prefab;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // One string table collection per tool, like the other tools. Every project locale gets the
        // display name as a placeholder so the button is never blank; translate it in the Localization Tables window.
        static (TableReference, long) CreateStringTable(Job job)
        {
            var collection = LocalizationEditorSettings.CreateStringTableCollection(job.TableName, $"{job.Folder}/Localization");
            var entry = collection.SharedData.AddKey(k_ToolNameKey);
            foreach (var table in collection.StringTables)
            {
                table.AddEntry(entry.Id, job.displayName);
                EditorUtility.SetDirty(table);
            }
            EditorUtility.SetDirty(collection.SharedData);
            return (collection.TableCollectionNameReference, entry.Id);
        }

        static StreamingToolAsset CreateToolAsset(Job job, GameObject prefab, TableReference table, long entryId)
        {
            var asset = ScriptableObject.CreateInstance<StreamingToolAsset>();
            typeof(StreamingToolAsset)
                .GetField("toolName", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(asset, new LocalizedString(table, entryId));
            asset.toolPrefab = prefab;
            asset.resizablePanel = job.resizablePanel;
            if (!string.IsNullOrEmpty(job.iconPath))
                asset.toolIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(job.iconPath);
            AssetDatabase.CreateAsset(asset, job.ToolAssetPath);
            return asset;
        }

        static string[] RegisterInSubmenu(StreamingToolAsset toolAsset)
        {
            var root = PrefabUtility.LoadPrefabContents(SubmenuPrefabPath);
            try
            {
                var submenu = root.GetComponentInChildren<StreamToolSubmenuController>(true)
                              ?? throw new InvalidOperationException($"No StreamToolSubmenuController in '{SubmenuPrefabPath}'.");
                AppendToArray(submenu, "submenuToolAssets", toolAsset);
                PrefabUtility.SaveAsPrefabAsset(root, SubmenuPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            return new[] { SubmenuPrefabPath };
        }

        static string[] RegisterInToolbar(StreamingToolAsset toolAsset)
        {
            ThrowIfToolbarScenesDirty();
            foreach (var path in ToolbarScenePaths)
            {
                var scene = SceneManager.GetSceneByPath(path);
                var openedHere = !scene.isLoaded;
                if (openedHere)
                    scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    var controller = scene.GetRootGameObjects()
                                         .SelectMany(r => r.GetComponentsInChildren<StreamToolsController>(true))
                                         .FirstOrDefault()
                                     ?? throw new InvalidOperationException($"No StreamToolsController in '{path}'.");
                    AppendToArray(controller, "streamingToolAssets", toolAsset);
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                        throw new InvalidOperationException($"Could not save '{path}'.");
                }
                finally
                {
                    if (openedHere)
                        EditorSceneManager.CloseScene(scene, true);
                }
            }
            return ToolbarScenePaths;
        }

        static void AppendToArray(UnityEngine.Object target, string arrayField, UnityEngine.Object element)
        {
            var serialized = new SerializedObject(target);
            var array = serialized.FindProperty(arrayField);
            array.arraySize++;
            array.GetArrayElementAtIndex(array.arraySize - 1).objectReferenceValue = element;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static void ThrowIfToolbarScenesDirty()
        {
            foreach (var path in ToolbarScenePaths)
            {
                var scene = SceneManager.GetSceneByPath(path);
                if (scene.isLoaded && scene.isDirty)
                    throw new InvalidOperationException($"Save or discard the changes in '{path}' first: adding a toolbar tool edits and saves that scene.");
            }
        }

        static string AsmdefText(Job job) =>
$@"{{
    ""name"": ""{job.AssemblyName}"",
    ""rootNamespace"": ""{job.AssemblyName}"",
    ""references"": [
        ""Unity.Industry.Viewer.Shared"",
        ""Unity.Industry.Viewer.Streaming"",
        ""Unity.AppUI"",
        ""Unity.Localization"",
        ""Unity.InputSystem""
    ],
    ""includePlatforms"": [],
    ""excludePlatforms"": [],
    ""allowUnsafeCode"": false,
    ""overrideReferences"": false,
    ""precompiledReferences"": [],
    ""autoReferenced"": true,
    ""defineConstraints"": [],
    ""versionDefines"": [],
    ""noEngineReferences"": false
}}
";

        static string ControllerText(Job job) =>
$@"namespace {job.AssemblyName}
{{
    // Business logic of the {job.displayName} tool. Keep UI code in {job.UIControllerClass}.
    // The tool's prefab is instantiated when the tool is selected and destroyed when another tool
    // is selected, so per-session state belongs here and is gone when the tool closes.
    public class {job.ControllerClass} : StreamToolControllerBase
    {{
        public override void OnToolOpened()
        {{
            ToolOpened?.Invoke();
        }}

        public override void OnToolClosed()
        {{
            ToolClosed?.Invoke();
        }}
    }}
}}
";

        static string UIControllerText(Job job) =>
$@"using UnityEngine;
using UnityEngine.UIElements;

namespace {job.AssemblyName}
{{
    // UI of the {job.displayName} tool: binds the panel from ""{Path.GetFileName(job.PanelPath)}"" to {job.ControllerClass}.
    public class {job.UIControllerClass} : StreamToolUIBase
    {{
        [SerializeField]
        private StyleSheet m_StyleSheet;

        private {job.ControllerClass} m_ToolController;

        // Called each time the tool panel opens. 'parent' is the panel's root element.
        public override void InitializeUI(UIDocument uiDocument, VisualElement parent, GameObject controller)
        {{
            m_PanelDocument = uiDocument;
            m_ToolController = m_Controller as {job.ControllerClass};
            if (parent == null)
                return;

            if (m_StyleSheet != null && !parent.styleSheets.Contains(m_StyleSheet))
                parent.styleSheets.Add(m_StyleSheet);

            // Query the elements declared in the panel UXML here and subscribe to their events.
        }}

        // Undo everything InitializeUI subscribed to.
        public override void UninitializeUI()
        {{
        }}

        private void OnDestroy()
        {{
            UninitializeUI();
        }}
    }}
}}
";

        // The panel's first child is what the tool panel shows.
        static string PanelText(Job job) =>
$@"<ui:UXML xmlns:ui=""UnityEngine.UIElements"" xmlns:appui=""Unity.AppUI.UI"" editor-extension-mode=""False"">
    <ui:VisualElement name=""{job.identifier}Panel"" class=""{job.identifier.ToLowerInvariant()}-tool-panel"">
        <appui:Text text=""{job.displayName} tool"" />
    </ui:VisualElement>
</ui:UXML>
";

        static string StyleText(Job job) =>
$@".{job.identifier.ToLowerInvariant()}-tool-panel {{
    padding: 8px;
}}
";
    }
}
