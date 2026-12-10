using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RuntimeGizmos;
using UnityEngine;
using UnityEngine.UIElements;
using Unity.Cloud.Common;
using Unity.Cloud.DataStreaming.Runtime;
using Unity.AppUI.UI;
using Unity.Cloud.DataStreaming.Metadata;
using Unity.Mathematics;
using Unity.Cloud.HighPrecision.Runtime;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using Unity.Industry.Viewer.Assets;
using Vector3Field = Unity.AppUI.UI.Vector3Field;
using Button = Unity.AppUI.UI.Button;
using System.Collections;
using Unity.Industry.Viewer.Shared;
#if ENABLE_MULTIPLAY
using Unity.Collections;
#endif

namespace Unity.Industry.Viewer.Streaming.Hierarchy
{
    public partial class HierarchyToolUIController
    {
        private void OnTabChanged(ChangeEvent<int> evt)
        {
            ShowTab(evt.newValue);
        }

        private void ShowTab(int tabIndex)
        {
            if (m_HierarchyTabContainer != null)
            {
                m_HierarchyTabContainer.style.display = tabIndex == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (m_MetadataTabContainer != null)
            {
                m_MetadataTabContainer.style.display = tabIndex == 1 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // Renders the metadata for the currently-selected instance into the Metadata tab.
        // Ported from MetadataToolUIController so the tab works while the Hierarchy tool is open.
        private void OnMetadataForSelection(List<MetadataInstance> found)
        {
            if (m_MetadataScrollView == null) return;

            m_MetadataScrollView.Clear();

            if (found == null || found.Count == 0)
            {
                m_MetadataInstancesFound?.Clear();
                m_SearchField?.SetValueWithoutNotify(string.Empty);
                m_SearchField?.SetEnabled(false);
                return;
            }

            m_MetadataInstancesFound ??= new List<MetadataInstance>();
            m_MetadataInstancesFound.Clear();
            m_MetadataInstancesFound.AddRange(found);

            RenderMetadata(string.Empty);
            m_SearchField?.SetEnabled(m_MetadataScrollView.childCount != 0);
        }

        private void OnSearchFieldChanging(ChangingEvent<string> evt)
        {
            if (m_MetadataInstancesFound == null || m_MetadataInstancesFound.Count == 0) return;
            RenderMetadata(evt.newValue);
        }

        private void OnSearchFieldChanged(ChangeEvent<string> evt)
        {
            if (m_MetadataInstancesFound == null || m_MetadataInstancesFound.Count == 0) return;
            RenderMetadata(evt.newValue);
        }

        private void RenderMetadata(string searchValue)
        {
            m_MetadataScrollView.Clear();
            foreach (var instance in m_MetadataInstancesFound)
            {
                AddMetadataRows(instance.Properties, searchValue);
            }
        }

        private void AddMetadataRows(IReadOnlyDictionary<string, IMetadataValue> metadata, string searchValue)
        {
            foreach (var key in metadata.Keys)
            {
                if (!string.IsNullOrEmpty(searchValue) &&
                    key.IndexOf(searchValue, StringComparison.OrdinalIgnoreCase) < 0 &&
                    metadata[key].ToString().IndexOf(searchValue, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var entry = new VisualElement();
                entry.AddToClassList("MetadataEntry");
                entry.RegisterCallback<ClickEvent>(OnMetadataEntryClicked);

                var keyText = new Text($"{key}");
                keyText.AddToClassList("MetadataKey");
                var valueText = new Text(metadata[key].ToString());
                valueText.AddToClassList("MetadataValue");
                entry.Add(keyText);
                entry.Add(valueText);
                m_MetadataScrollView.Add(entry);
            }
        }

        private void OnMetadataEntryClicked(ClickEvent evt)
        {
            foreach (var selected in m_MetadataScrollView.Query(className: k_SelectedClass).ToList())
            {
                selected.RemoveFromClassList(k_SelectedClass);
            }
            if (evt.currentTarget is not VisualElement target) return;
            target.ToggleInClassList(k_SelectedClass);
        }
    }
}
