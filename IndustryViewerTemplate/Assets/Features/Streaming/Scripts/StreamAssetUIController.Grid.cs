using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unity.AppUI.Core;
using Unity.AppUI.UI;
using Unity.Cloud.Assets;
using Unity.Industry.Viewer.Assets;
using Unity.Industry.Viewer.Identity;
using Unity.Industry.Viewer.Shared;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;
using AssetInfo = Unity.Industry.Viewer.Assets.AssetInfo;
using Button = Unity.AppUI.UI.Button;

namespace Unity.Industry.Viewer.Streaming
{
    public partial class StreamAssetUIController
    {
        private void GridBindItem(VisualElement item, int index)
        {
            if(index < 0) return;
            AssetInfo? assetInfo = SharedUIManager.Instance.AssetGridView.itemsSource[index] as AssetInfo?;
            var ui = item.Q<VisualElement>("3DDSAssetUILayout");
            StreamingUILayoutController controller = null;
            if (ui == null)
            {
                ui = m_AssetItem3DDSUITemplate.Instantiate().Children().First();
                ui.name = "3DDSAssetUILayout";
                ui.contentContainer.style.position = Position.Absolute;
                var itemUI = item.Q<VisualElement>("ItemUI");
                itemUI.Add(ui);
            }
            
            var directDownloadAssetButton = item.Q<IconButton>(k_DirectDownload3DDSButtonName);
            
            var directStreamButton = item.Q<ActionButton>(k_3DDSButtonName);
            
            if(ui.userData != null && ui.userData is StreamingUILayoutController existingController)
            {
                existingController.Dispose();
                ui.userData = null;
            }
            
            controller = new StreamingUILayoutController(assetInfo.Value, 
                directDownloadAssetButton, directStreamButton,
                DownloadAsset, DirectStreamAsset);

            ui.userData = controller;
            
            directDownloadAssetButton.style.display = DisplayStyle.Flex;
            directDownloadAssetButton.clicked -= controller.OnDownloadAsset;
            directDownloadAssetButton.clicked += controller.OnDownloadAsset;
            if (IdentityController.GuestMode)
            {
                directDownloadAssetButton.style.display = DisplayStyle.None;
            }
            else
            {
                if (assetInfo.Value.Asset is OfflineAsset || Application.platform == RuntimePlatform.WebGLPlayer)
                {
                    directDownloadAssetButton.DisplayOff();
                }
                else
                {
                    if (directDownloadAssetButton.ClassListContains("downloaded"))
                    {
                        directDownloadAssetButton.RemoveFromClassList("downloaded");
                    }
                    if (directDownloadAssetButton.ClassListContains("notDownloaded"))
                    {
                        directDownloadAssetButton.RemoveFromClassList("notDownloaded");
                    }
                    if (directDownloadAssetButton.ClassListContains("incorrectVersion"))
                    {
                        directDownloadAssetButton.RemoveFromClassList("incorrectVersion");
                    }
                    var hasDownloaded = StreamingUtils.CheckHasLocalAsset(assetInfo.Value.Asset, false, out var ver);
                    if (hasDownloaded)
                    {
                        var versionMatched = ver == assetInfo.Value.Properties.Value.FrozenSequenceNumber;
                        directDownloadAssetButton.AddToClassList(versionMatched? "downloaded" : "incorrectVersion");
                        if (!versionMatched)
                        {
                            //Enable download button
    #if !UNITY_WEBGL || UNITY_EDITOR
                            directDownloadAssetButton.SetEnabled(true);
    #endif
                        }
                        else
                        {
                            directDownloadAssetButton.SetEnabled(false);
                        }
                    }
                    else
                    {
                        directDownloadAssetButton.AddToClassList("notDownloaded");
                        //Enable download button
    #if !UNITY_WEBGL || UNITY_EDITOR
                        directDownloadAssetButton.SetEnabled(true);
    #endif
                    }
                }
            }
            
            if (!m_IsDownOffloadFunctionalityActive)
            {
                directDownloadAssetButton.SetEnabled(false);
            }

            directStreamButton.SetDisplay(m_IsStreamFunctionalityActive);
            directStreamButton.clicked -= controller.DirectStreamAsset;
            directStreamButton.clicked += controller.DirectStreamAsset;
        }

        private void GridUnbindItem(VisualElement item, int index)
        {
            var itemUI = item.Q<VisualElement>("ItemUI");
            var _3ddsAssetUILayout = itemUI.Q<VisualElement>("3DDSAssetUILayout");
            if (_3ddsAssetUILayout.userData is not StreamingUILayoutController controller) return;
            var directDownloadAssetButton = item.Q<IconButton>(k_DirectDownload3DDSButtonName);
            
            if(directDownloadAssetButton.ClassListContains("downloaded"))
            {
                directDownloadAssetButton.RemoveFromClassList("downloaded");
            }
            if(directDownloadAssetButton.ClassListContains("notDownloaded"))
            {
                directDownloadAssetButton.RemoveFromClassList("notDownloaded");
            }
            if(directDownloadAssetButton.ClassListContains("incorrectVersion"))
            {
                directDownloadAssetButton.RemoveFromClassList("incorrectVersion");
            }
            directDownloadAssetButton.clicked -= controller.OnDownloadAsset;
            
            var directStreamButton = item.Q<ActionButton>(k_3DDSButtonName);
            directStreamButton.clicked -= controller.DirectStreamAsset;
            
            controller.Dispose();
            _3ddsAssetUILayout.userData = null;
        }

        private void AssetDeselected()
        {
            if (m_DownloadStreamingAssetButton != null)
            {
                m_DownloadStreamingAssetButton.userData = null;
            }
            m_currentOpenedAsset = null;
        }
    }
}
