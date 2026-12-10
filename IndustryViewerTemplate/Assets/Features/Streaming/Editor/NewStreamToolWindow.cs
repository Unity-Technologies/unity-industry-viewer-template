using System;
using UnityEditor;
using UnityEngine;

namespace Unity.Industry.Viewer.Streaming.Editor
{
    // Tools > Industry Viewer > New Stream Tool...: a front end for NewStreamToolCreator.Create.
    public class NewStreamToolWindow : EditorWindow
    {
        string m_ToolName = string.Empty;
        StreamToolPlacement m_Placement = StreamToolPlacement.Submenu;
        Texture2D m_Icon;
        bool m_ResizablePanel;

        [MenuItem("Tools/Industry Viewer/New Stream Tool...")]
        static void Open()
        {
            var window = GetWindow<NewStreamToolWindow>(true, "New Stream Tool");
            window.minSize = new Vector2(420, 230);
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Creates the tool's assembly, controller and UI scripts, panel UXML/USS, prefab, string table and " +
                "StreamingToolAsset under Assets/Streaming Tool, then adds the tool to the streaming UI. " +
                "Unity recompiles in between; watch the Console for the result.", MessageType.Info);

            m_ToolName = EditorGUILayout.TextField(new GUIContent("Tool name", "For example \"Ruler\". Letters, digits and spaces."), m_ToolName);
            m_Placement = (StreamToolPlacement)EditorGUILayout.EnumPopup(
                new GUIContent("Placement", "Submenu: listed in the more-tools submenu (edits SubTool.prefab).\n" +
                                            "Toolbar: its own toolbar button (edits and saves both Streaming scenes)."), m_Placement);
            m_Icon = (Texture2D)EditorGUILayout.ObjectField(new GUIContent("Icon", "Optional. Can be set later on the tool asset."), m_Icon, typeof(Texture2D), false);
            m_ResizablePanel = EditorGUILayout.Toggle(new GUIContent("Resizable panel", "Let users resize the tool panel."), m_ResizablePanel);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(m_ToolName) || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Create"))
                {
                    try
                    {
                        NewStreamToolCreator.Create(m_ToolName, m_Placement, m_Icon, m_ResizablePanel);
                        Close();
                    }
                    catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
                    {
                        EditorUtility.DisplayDialog("New Stream Tool", e.Message, "OK");
                    }
                }
            }
        }
    }
}
