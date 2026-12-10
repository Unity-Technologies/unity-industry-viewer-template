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
        private void HierarchyItemExpanded(TreeViewExpansionChangedArgs args)
        {
            if(!args.isExpanded)
            {
                return;
            }
            var id = args.id;
            var item = m_HierarchyTreeView.GetItemDataForId<InstanceData>(id);
            if (!m_HierarchyTreeView.viewController.HasChildren(id)) return;
            var allChildren = m_HierarchyTreeView.viewController.GetChildrenIds(id);
            if(allChildren.Count() == 1)
            {
                var firstChild = allChildren.First();
                if (m_HierarchyTreeView.GetItemDataForId<InstanceData>(firstChild).IsPlaceholder)
                {
                    m_HierarchyTreeView.TryRemoveItem(firstChild);
                    HierarchyToolController.QueryStarted?.Invoke(id, item);
                }
            }
        }
        
        private void HierarchyUnbindItem(VisualElement element, int arg2)
        {
            var visibilityButton = element.Q<IconButton>(k_VisibilityButtonName);
            var binButton = element.Q<IconButton>(k_BinButtonName);
            
            element.UnregisterCallback<PointerDownEvent>(OnFocusToInstance);
            
            visibilityButton.UnregisterCallback<ClickEvent>(OnVisibilityButtonClicked);
            if(binButton.style.display == DisplayStyle.None || !binButton.enabledSelf) return;
            binButton.UnregisterCallback<ClickEvent>(OnBinButtonClicked);
        }

        private void HierarchyBindItem(VisualElement element, int index)
        {
            var item = m_HierarchyTreeView.GetItemDataForIndex<InstanceData>(index);
            if (item == null || element == null || item.StreamingModel == null)
            {
                return;
            }
            
            element.RegisterCallback<PointerDownEvent>(OnFocusToInstance);
            
            var visibilityButton = element.Q<IconButton>(k_VisibilityButtonName);
            var binButton = element.Q<IconButton>(k_BinButtonName);
            
            visibilityButton.UnregisterCallback<ClickEvent>(OnVisibilityButtonClicked);
            binButton.UnregisterCallback<ClickEvent>(OnBinButtonClicked);
            element.name = "Data";
            element.userData = item;
            
            var text = element.Q<Text>(k_HierarchyItemToggleLabelName);
            text.text = string.Empty;
            
            if (item.Instance != null)
            {
                if (item.Instance.AncestorIds.Count == 0)
                {
                    binButton.style.display = DisplayStyle.Flex;
                    binButton.SetEnabled(item.StreamingModel.Asset != StreamingModelController.StreamingAsset.Value.Asset);

                    if (binButton.enabledSelf)
                    {
                        binButton.RegisterCallback<ClickEvent>(OnBinButtonClicked);
                    }

                    text.text = GetAssetInstanceName(item.StreamingModel);
                }
                else
                {
                    binButton.DisplayOff();
                    text.text = item.Name;
                }
                
                if (m_HierarchyController != null)
                {
                    if (item.Instance.AncestorIds.Count == 0)
                    {
                        visibilityButton.icon = item.StreamingModel.gameObject.activeSelf? k_CubeIconName : k_HiddenCubeIconName;
                    }
                    else
                    {
                        bool isCurrentlyInvisible =
                            m_HierarchyController.HierarchyToolSceneListener.IsCurrentlyHidden(
                                item.StreamingModel.ModelStream.Id, item.Instance.Id);
                        visibilityButton.icon = !isCurrentlyInvisible ? k_CubeIconName : k_HiddenCubeIconName;
                    }
                }
            }
            else
            {
                binButton.DisplayOn();
                binButton.SetEnabled(item.StreamingModel.Asset != StreamingModelController.StreamingAsset.Value.Asset);

                if (binButton.enabledSelf)
                {
                    binButton.RegisterCallback<ClickEvent>(OnBinButtonClicked);
                }

                text.text = GetAssetInstanceName(item.StreamingModel);
                visibilityButton.icon = item.StreamingModel.gameObject.activeSelf ? k_CubeIconName : k_HiddenCubeIconName;
            }

            visibilityButton.RegisterCallback<ClickEvent>(OnVisibilityButtonClicked);
        }

        private string GetAssetInstanceName(StreamingModel streamingModel)
        {
            var modelIndex = streamingModel.InstanceNumber;
            var indexString = modelIndex > 1 ? $" ({modelIndex})" : string.Empty;
            return $"{streamingModel.AssetName}{indexString} v.{streamingModel.Version}";
        }

        private void OnFocusToInstance(PointerDownEvent evt)
        {
            float currentTime = Time.unscaledTime;
            bool isDoubleTap = false;
            if (evt.pointerType == UnityEngine.UIElements.PointerType.touch || evt.pointerType == UnityEngine.UIElements.PointerType.tracked)
            {
                if (currentTime - m_LastTapTime < k_DoubleTapThreshold)
                {
                    isDoubleTap = true;
                }
                m_LastTapTime = currentTime;
            }
            else if (evt.clickCount == 2)
            {
                isDoubleTap = true;
            }

            if (!isDoubleTap) return;

            var clickedElement = evt.target as VisualElement;
            var dataElement = ReturnDataVisualElement(clickedElement);
            if (dataElement?.userData is not InstanceData instanceData || instanceData.Instance == null)
            {
                return;
            }

            // Fast path: geometry already present on the item.
            if (TryFocusToInstance(instanceData.Instance, instanceData.StreamingModel))
            {
                return;
            }

            // Hierarchy items are queried without geometry (Geometry is an opt-in OptionalData
            // field), so fetch just this instance's bounding box on demand, then focus.
            _ = FocusToInstanceAsync(instanceData);
        }

        // Focuses the camera on the instance if it carries a bounding box; returns false if it has none.
        private bool TryFocusToInstance(MetadataInstance instance, StreamingModel streamingModel)
        {
            if (instance == null || streamingModel == null) return false;
            if (!instance.Geometry.HasValue || !instance.Geometry.Value.BoundingBox.HasValue)
            {
                return false;
            }

            var boundingBox = instance.Geometry.Value.BoundingBox.Value;
            double3 modelPosition = new double3(streamingModel.transform.position.x, streamingModel.transform.position.y, streamingModel.transform.position.z);
            var newBounds = new DoubleBounds(modelPosition + boundingBox.Center, boundingBox.Size);
            NavigationController.FocusToPoint?.Invoke(newBounds);
            return true;
        }

        // Queries only the clicked instance's geometry (bounding box) and focuses on it.
        private async Task FocusToInstanceAsync(InstanceData instanceData)
        {
            if (instanceData?.Instance == null || instanceData.Repository == null) return;

            try
            {
                var withGeometry = await instanceData.Repository
                    .Query()
                    .Select(MetadataPathCollection.None, new OptionalData(OptionalData.Fields.Geometry))
                    .WhereInstanceEquals(instanceData.Instance.Id)
                    .GetFirstOrDefaultAsync(CancellationToken.None);

                TryFocusToInstance(withGeometry, instanceData.StreamingModel);
            }
            catch (OperationCanceledException)
            {
                // Query canceled - ignore.
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void OnBinButtonClicked(ClickEvent evt)
        {
            var clickedElement = (IconButton)evt.target;
            var dataElement = ReturnDataVisualElement(clickedElement);
            var instanceData = dataElement.userData as InstanceData;
            if (instanceData == null)
            {
                return;
            }
            SetLoadingPanel(true);
            clickedElement.SetEnabled(false);
            StreamingModelController.RemoveStreamModel(instanceData.StreamingModel);
        }

        private static VisualElement ReturnDataVisualElement(VisualElement visualElement)
        {
            var currentElement = visualElement;
            while (currentElement != null && currentElement.name != "Data")
            {
                currentElement = currentElement.parent;
            }
            return currentElement;
        }
        

        private void OnVisibilityButtonClicked(ClickEvent evt)
        {
            var clickedElement = (IconButton)evt.target;
            var dataElement = ReturnDataVisualElement(clickedElement);
            var instanceData = dataElement.userData as InstanceData;
            if (instanceData == null)
            {
                return;
            }

            if (instanceData.Instance == null || instanceData.Instance.AncestorIds.Count == 0)
            {
                var currentActive = instanceData.StreamingModel.gameObject.activeSelf;
                instanceData.StreamingModel.gameObject.SetActive(!instanceData.StreamingModel.gameObject.activeSelf);
                clickedElement.icon = !currentActive ? k_CubeIconName : k_HiddenCubeIconName;
                HierarchyToolController.InstanceVisibilityChanged?.Invoke(instanceData, !currentActive);
            }
            else
            {
                bool isCurrentlyInvisible =
                    m_HierarchyController.HierarchyToolSceneListener.IsCurrentlyHidden(
                        instanceData.StreamingModel.ModelStream.Id, instanceData.Instance.Id);
                clickedElement.icon = isCurrentlyInvisible ? k_CubeIconName : k_HiddenCubeIconName;
                HierarchyToolController.InstanceVisibilityChanged?.Invoke(instanceData, isCurrentlyInvisible);
            }
        }

        private void OnTreeViewItemsUpdated(int id, List<List<InstanceData>> list)
        {
            if (id == -1)
            {
                List<TreeViewItemData<InstanceData>> result = new();
                foreach (var instanceDataList in list)
                {
                    foreach (var instanceData in instanceDataList)
                    {
                        var children = new List<TreeViewItemData<InstanceData>>();
                        if (instanceData.Instance != null && instanceData.Instance.HasChildren)
                        {
                            m_LastInstanceId += 1;
                            children.Add(new(m_LastInstanceId, InstanceData.Placeholder));
                        }
                        m_LastInstanceId += 1;
                        var item = new TreeViewItemData<InstanceData>(m_LastInstanceId, instanceData, children);
                        result.Add(item);
                    }
                }
                m_HierarchyTreeView.userData = result;
                m_HierarchyTreeView.SetRootItems(result);
            }
            else
            {
                foreach (var instanceDataList in list)
                {
                    foreach (var instanceData in instanceDataList)
                    {
                        var children = new List<TreeViewItemData<InstanceData>>();
                        if (instanceData.Instance.HasChildren)
                        {
                            m_LastInstanceId += 1;
                            children.Add(new(m_LastInstanceId, InstanceData.Placeholder));
                        }
                        m_LastInstanceId += 1;
                        var item = new TreeViewItemData<InstanceData>(m_LastInstanceId, instanceData, children);
                        m_HierarchyTreeView.AddItem(item, id, -1, false);
                    }
                }
            }
            m_HierarchyTreeView.Rebuild();
            SetLoadingPanel(false);
            m_HierarchyTreeView.SetEnabled(true);
            if (m_Queue.Any())
            {
                if (!m_HierarchyTreeView.viewController.HasChildren(id)) return;
                var children = m_HierarchyTreeView.viewController.GetChildrenIds(id);
                
                foreach (var childId in children)
                {
                    var childItem = m_HierarchyTreeView.GetItemDataForId<InstanceData>(childId);
                    if (childItem == null) continue;
                    if(childItem.StreamModel.Id != m_TargetModelStreamId) continue;
                    if (childItem.IsPlaceholder)
                    {
                        continue;
                    }
                    if (childItem.Instance.Id == InstanceId.None) continue;
                    if (m_Queue.Peek() != childItem.Instance.Id) continue;
                    m_Queue.Dequeue();
                    m_HierarchyTreeView.TryRemoveItem(m_HierarchyTreeView.viewController.GetChildrenIds(childId).First());
                    HierarchyToolController.QueryStarted?.Invoke(childId, childItem);
                }
            } else if (!m_Queue.Any() && m_TargetInstanceID != InstanceId.None)
            {
                var children = m_HierarchyTreeView.viewController.GetChildrenIds(id);
                LookForTargetInstanceId(children);
            }
        }

        private void LookForTargetInstanceId(IEnumerable<int> children)
        {
            foreach (var child in children)
            {
                var childItem = m_HierarchyTreeView.GetItemDataForId<InstanceData>(child);
                if (childItem == null) return;
                if(childItem.StreamModel.Id != m_TargetModelStreamId) continue;
                if (childItem.Instance.Id == InstanceId.None) continue;
                if (childItem.Instance.Id != m_TargetInstanceID) continue;
                m_HierarchyTreeView.SetSelectionById(new int[] {child});
                m_HierarchyTreeView.ScrollToItemById(child);
                m_HierarchyTreeView.Focus();
                m_TargetInstanceID = InstanceId.None;
            }
        }
    }
}
