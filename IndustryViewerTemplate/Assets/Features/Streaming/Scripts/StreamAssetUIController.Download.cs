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
#if !UNITY_WEBGL || UNITY_EDITOR
        
        public async void ShowStreamingAssetDownload(AssetInfo assetInfo)
        {
            if (!m_IsDownOffloadFunctionalityActive)
            {
                m_OffloadAssetButton.DisplayOff();
                m_DownloadStreamingAssetButton.DisplayOff();
                return;
            }

            var currentVersionNumber = assetInfo.Properties.Value.FrozenSequenceNumber;
            string hashFolderName = StreamingUtils.ReturnHashName(assetInfo.Asset);
            
            if (!Directory.Exists(StreamingUtils.LocalStreamingAssetPath))
            {
                Directory.CreateDirectory(StreamingUtils.LocalStreamingAssetPath);
            }

            var matchingFolders = Directory.GetDirectories(StreamingUtils.LocalStreamingAssetPath, hashFolderName + "*");
            m_DownloadStreamingAssetButton.HideProgress();
            m_DownloadStreamingAssetButton.DisplayOn();
            m_DownloadStreamingAssetButton.SetEnabled(!IdentityController.GuestMode);
            
            m_DownloadStreamingAssetButton.userData = assetInfo;
            if (matchingFolders == null || matchingFolders.Length == 0)
            {
                if (!StreamingModelController.StreamingAsset.HasValue)
                {
                    bool canDownloadOfflineAsset = false;
                    if (assetInfo.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag))
                    {
                        canDownloadOfflineAsset = m_SourceDataSet != null;
                    }
                    else
                    {
                        canDownloadOfflineAsset = m_StreamingDataset != null;
                    }
                
                    m_DownloadStreamingAssetButton.SetDisplay(canDownloadOfflineAsset);
                }
                else
                {
                    m_DownloadStreamingAssetButton.DisplayOff();
                    _ = CanDownloadStreamingAsset(assetInfo);
                }

                m_OffloadAssetButton.DisplayOff();
                AssetsInfoUIToolkitController.UpdateVersionVE.ClearClassList();
                
                if (AssetsController.NewerVersionAsset.HasValue &&
                    AssetsController.NewerVersionAsset.Value == assetInfo)
                {
                    //Show the update version button
                    AssetsInfoUIToolkitController.ShowNewVersionVE();
                }
                else
                {
                    AssetsInfoUIToolkitController.UpdateVersionVE.DisplayOff();
                }
            }
            else
            {
                if (StreamingModelController.StreamingAsset.HasValue)
                {
                    if((StreamingModelController.StreamingAsset.Value.Asset is OfflineAsset)
                        && StreamingModelController.StreamingAsset.Value.Asset.Descriptor.AssetId == assetInfo.Asset.Descriptor.AssetId
                        && StreamingModelController.StreamingAsset.Value.Asset.Descriptor.ProjectDescriptor == assetInfo.Asset.Descriptor.ProjectDescriptor)
                    {
                        m_DownloadStreamingAssetButton.SetEnabled(false);
                        m_DownloadStreamingAssetButton.DisplayOff();
                        m_OffloadAssetButton.SetEnabled(false);
                        m_OffloadAssetButton.DisplayOff();
                        AssetsInfoUIToolkitController.UpdateVersionVE.DisplayOff();
                        return;
                    }
                }
                
                var firstOrDefault = matchingFolders.FirstOrDefault();
                var directoryName = new DirectoryInfo(firstOrDefault).Name;
                m_DownloadStreamingDataControllers ??= new Dictionary<IAsset, DownloadStreamingDataController>();
                if (directoryName.Contains("_temp") && !m_DownloadStreamingDataControllers.Keys.Any(x => x.Descriptor.AssetId == assetInfo.Asset.Descriptor.AssetId &&
                        x.Descriptor.ProjectDescriptor == assetInfo.Asset.Descriptor.ProjectDescriptor))
                {
                    m_DownloadStreamingAssetButton.DisplayOn();
                    m_DownloadStreamingAssetButton.SetEnabled(!IdentityController.GuestMode);
                    m_OffloadAssetButton.DisplayOff();
                }
                else
                {
                    if (m_DownloadStreamingDataControllers.Keys.Any(x => x.Descriptor.AssetId == assetInfo.Asset.Descriptor.AssetId 
                        && x.Descriptor.ProjectDescriptor == assetInfo.Asset.Descriptor.ProjectDescriptor))
                    {
                        m_DownloadStreamingAssetButton.DisplayOn();
                        m_DownloadStreamingAssetButton.ShowProgress();
                        m_OffloadAssetButton.DisplayOff();
                    }
                    else
                    {
                        var localVersion = int.Parse(directoryName.Split('_').Last());
                        
                        bool enable = false;
                        if (assetInfo.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag))
                        {
                            enable = currentVersionNumber != localVersion && m_SourceDataSet != null && !ContainsDownloadController(assetInfo.Asset);
                        }
                        else
                        {
                            enable = currentVersionNumber != localVersion && (m_StreamingDataset != null) && !ContainsDownloadController(assetInfo.Asset);
                        }

                            AssetsInfoUIToolkitController.UpdateVersionVE.DisplayOn();
                            AssetsInfoUIToolkitController.UpdateVersionVE.ClearClassList();

                            AssetsInfoUIToolkitController.UpdateVersionVE.AddToClassList(localVersion == currentVersionNumber ? "LocalUpToUpdate" : "UpdateLocalVersion");
                            if (localVersion == currentVersionNumber)
                            {
                                AssetsInfoUIToolkitController.UpdateVersionButton.parent.DisplayOff();
                                AssetsInfoUIToolkitController.UpdateVersionVE.Q<Icon>().iconName = "download";
                                var text = AssetsInfoUIToolkitController.UpdateVersionVE.Q<Text>();
                                text.text = await m_ReadyForLocalStreamingLocalizedString.GetTitleLocalizedStringForAppUIAsync();
                            }
                            else
                            {
                                AssetsInfoUIToolkitController.UpdateVersionButton.parent.DisplayOn();
                                AssetsInfoUIToolkitController.UpdateVersionButtonAction = OnDownloadButtonPress;
                                if (m_DownloadStreamingDataControllers.Keys.Any(x => x.Descriptor.AssetId == assetInfo.Asset.Descriptor.AssetId &&
                                        x.Descriptor.ProjectDescriptor == assetInfo.Asset.Descriptor.ProjectDescriptor))
                                {
                                    AssetsInfoUIToolkitController.UpdateVersionButton.SetEnabled(false);
                                }
                                else
                                {
                                    AssetsInfoUIToolkitController.UpdateVersionButton.SetEnabled(true);
                                }
                                AssetsInfoUIToolkitController.UpdateVersionVE.Q<Icon>().iconName = "download";
                                var text = AssetsInfoUIToolkitController.UpdateVersionVE.Q<Text>();
                                text.text = await m_UpdateLocalStreamingLocalizedString.GetTitleLocalizedStringForAppUIAsync();
                                var button = AssetsInfoUIToolkitController.UpdateVersionVE.Q<Button>();
                                button.title = await m_UpdateLocalizedString.GetTitleLocalizedStringForAppUIAsync();
                                //Also change the download text to update on button
                            }

                        m_DownloadStreamingAssetButton.SetDisplay(enable);
                        m_DownloadStreamingAssetButton.SetEnabled(!IdentityController.GuestMode);
                        var display = currentVersionNumber == localVersion && !m_DownloadStreamingAssetButton.IsDisplayOn() && m_IsDownOffloadFunctionalityActive;
                        m_OffloadAssetButton.SetDisplay(display);
                        m_OffloadAssetButton.SetEnabled(m_OffloadAssetButton.IsDisplayOn());
                    }
                }
            }

            async Task CanDownloadStreamingAsset(AssetInfo assetInfo)
            {
                var canDownload = assetInfo.Properties.Value.IsLayout() || await HasStreamableDataset(assetInfo);
                m_DownloadStreamingAssetButton.SetDisplay(canDownload);
            }
        }

        private async void OnRemoveCacheButtonPress()
        {
            if(m_TopActionModal != null) return;
            
            bool isLayoutAsset = false;
            string orgId = string.Empty;
            string projectId = string.Empty;
            string assetId = string.Empty;
            
            if (!SharedUIManager.SelectedAsset.HasValue) return;

            if (SharedUIManager.SelectedAsset.Value.Asset is OfflineAsset offlineAsset)
            {
                isLayoutAsset = offlineAsset.OfflineAssetInfo.layout;
            }
            else
            {
                isLayoutAsset = SharedUIManager.SelectedAsset.Value.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag);
            }
            
            orgId = SharedUIManager.SelectedAsset.Value.Asset.Descriptor.OrganizationId.ToString();
            projectId = SharedUIManager.SelectedAsset.Value.Asset.Descriptor.ProjectId.ToString();
            assetId = SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId.ToString();

            var isReferencedAssets = false;
            
            if (!isLayoutAsset)
            {
                isReferencedAssets = CheckIfAssetIsAReferenceOfOtherDownloadedLayoutAssets(orgId, projectId, assetId);
            }
            
            LocalizedString description;
            if (!isReferencedAssets)
            {
                description = isLayoutAsset
                    ? m_RemoveLayoutAssetDescriptionLocalizedString
                    : m_RemoveAssetDescriptionLocalizedString;
            }
            else
            {
                description = m_RemoveReferencedAssetDescriptionLocalizedString;
            }
            
            var dialog = new AlertDialog()
            {
                title = await m_RemoveAssetTitleLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                description = await description.GetTitleLocalizedStringForAppUIAsync(),
                variant = AlertSemantic.Confirmation
            };
            
            dialog.SetPrimaryAction(97, await m_RemoveLocalizedString.GetTitleLocalizedStringForAppUIAsync(), () =>
            {
                if (isLayoutAsset)
                {
                    //Remove all referenced assets
                    
                    string hashFolderName = StreamingUtils.ReturnHashName(SharedUIManager.SelectedAsset.Value.Asset);
                    
                    var matchingFolders = Directory.GetDirectories(StreamingUtils.LocalStreamingAssetPath, hashFolderName + "*");
                    var offlineLayoutJson = Path.Combine(StreamingUtils.LocalStreamingAssetPath, matchingFolders.First(),
                        StreamingUtils.LayoutJson);
                    
                    if (!File.Exists(offlineLayoutJson)) return;
                    
                    var json = File.ReadAllText(offlineLayoutJson);
                    var layoutJson = JsonConvert.DeserializeObject<LayoutJson>(json);
                    
                    var assetsSource = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
                    
                    List<AssetInfo> offlineAssetInfos = new List<AssetInfo>();
                    StreamingUtils.FindAllOfflineAssets(ref offlineAssetInfos, out _);
                    
                    var layoutAssets = offlineAssetInfos.Where(x => ((OfflineAsset)x.Asset).OfflineAssetInfo.tags != null && ((OfflineAsset)x.Asset).OfflineAssetInfo.tags.Contains(StreamingUtils.LayoutTag))
                        .Where(x => !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.organizationId, orgId) ||
                                    !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.projectId, projectId) ||
                                    !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.assetId, assetId))
                        .ToList();

                    List<LayoutModelEntity> layoutModelEntitiesToSkip = null;
                    
                    foreach (var assetToBeDeletedInThisLayout in layoutJson.LayoutModels)
                    {
                        //Loop through all layout models and remove the asset, but checking if the asset is referenced in other layout assets
                        foreach (var layoutAsset in layoutAssets)
                        {
                            hashFolderName = StreamingUtils.ReturnHashName(layoutAsset.Asset);
                            matchingFolders = Directory.GetDirectories(StreamingUtils.LocalStreamingAssetPath, hashFolderName + "*");
                            var tempOfflineLayoutJsonPath = Path.Combine(StreamingUtils.LocalStreamingAssetPath, matchingFolders.First(),
                                StreamingUtils.LayoutJson);
                            if (!File.Exists(tempOfflineLayoutJsonPath)) continue;
                            var layoutInfoInOtherLayout = JsonConvert.DeserializeObject<LayoutJson>(File.ReadAllText(tempOfflineLayoutJsonPath));
                            
                            if (layoutInfoInOtherLayout.LayoutModels.Any(x => string.Equals(x.assetID, assetToBeDeletedInThisLayout.assetID) &&
                                                                    string.Equals(x.projectID, assetToBeDeletedInThisLayout.projectID) &&
                                                                    string.Equals(x.orgID, assetToBeDeletedInThisLayout.orgID)))
                            {
                                layoutModelEntitiesToSkip ??= new List<LayoutModelEntity>();
                                if(layoutModelEntitiesToSkip.Any(x => string.Equals(x.assetID, assetToBeDeletedInThisLayout.assetID) &&
                                                                    string.Equals(x.projectID, assetToBeDeletedInThisLayout.projectID) &&
                                                                    string.Equals(x.orgID, assetToBeDeletedInThisLayout.orgID)))
                                {
                                    continue;
                                }
                                layoutModelEntitiesToSkip.Add(assetToBeDeletedInThisLayout);
                            }
                        }
                    }
                    
                    foreach (var layoutModelEntity in layoutJson.LayoutModels)
                    {
                        //Check if the asset is referenced in other layout assets and skip it if it is
                        if(layoutModelEntitiesToSkip != null && layoutModelEntitiesToSkip.Any(x => string.Equals(x.assetID, layoutModelEntity.assetID) &&
                                                                    string.Equals(x.projectID, layoutModelEntity.projectID) &&
                                                                    string.Equals(x.orgID, layoutModelEntity.orgID)))
                        {
                            continue;
                        }
                        
                        StreamingUtils.RemoveCache(layoutModelEntity, null);
                        if(assetsSource == null) continue;

                        if (assetsSource.Any(x => x.Asset.Descriptor.AssetId.ToString() == layoutModelEntity.assetID &&
                                                  x.Asset.Descriptor.ProjectId.ToString() ==
                                                  layoutModelEntity.projectID &&
                                                  x.Asset.Descriptor.OrganizationId.ToString() ==
                                                  layoutModelEntity.orgID))
                        {
                            AssetInfo assetInfo = assetsSource.FirstOrDefault(x => x.Asset.Descriptor.AssetId.ToString() == layoutModelEntity.assetID &&
                                x.Asset.Descriptor.ProjectId.ToString() == layoutModelEntity.projectID &&
                                x.Asset.Descriptor.OrganizationId.ToString() == layoutModelEntity.orgID);
                        
                            if (assetInfo == null) continue;
                            var index = GetAssetIndex(assetsSource, assetInfo);
                            if (index == -1) continue;
                            var item = SharedUIManager.Instance.AssetGridView.Q(SharedUIManager.ItemNameFromIndex(index));
                            if (item == null) continue;
                            var directDownloadAssetButton = item.Q<IconButton>(k_DirectDownload3DDSButtonName);
                            UpdateButtonClassList(directDownloadAssetButton, assetInfo, false);
                        }
                    }
                }

                RemoveDownloadedAsset();
            });

            if (isLayoutAsset)
            {
                dialog.SetSecondaryAction(96, await m_PreserveLocalizedString.GetTitleLocalizedStringForAppUIAsync(), RemoveDownloadedAsset);
            }
            
            dialog.SetCancelAction(0, await m_CancelLocalizedString.GetTitleLocalizedStringForAppUIAsync());
            m_TopActionModal = Modal.Build(m_AssetInfoPanelTop, dialog);
            m_TopActionModal.dismissed += TopActionModalOnDismissed;

            m_TopActionModal.Show();
            
            return;
            
            void TopActionModalOnDismissed(Modal arg1, DismissType arg2)
            {
                m_TopActionModal.dismissed -= TopActionModalOnDismissed;
                m_TopActionModal = null;
            }

            async void RemoveDownloadedAsset()
            {
                StreamingUtils.RemoveCache(SharedUIManager.SelectedAsset.Value.Asset, CallbackAfterRemovedCache);
                
                if (!NetworkDetector.RequestedOfflineMode)
                {
                    ShowStreamingAssetDownload(SharedUIManager.SelectedAsset.Value);
                    Refresh3DDSAssetUI(SharedUIManager.SelectedAsset.Value, false);
                }
                else
                {
                    var offlineAsset = StreamingUtils.ReturnOfflineAsset(SharedUIManager.SelectedAsset.Value.Asset.Descriptor.OrganizationId.ToString(),
                        SharedUIManager.SelectedAsset.Value.Asset.Descriptor.ProjectId.ToString(),
                        SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId.ToString());
                    
                    OfflineModeAssetsController.AssetOffloaded?.Invoke(SharedUIManager.SelectedAsset.Value);
                    
                    if (offlineAsset == null)
                    {
                        SharedUIManager.SelectedAsset = null;
                    }
                }
                
                var toast = Toast.Build(m_AssetInfoPanelTop, await m_Toast_AssetRemovedLocalizedString.GetTitleLocalizedStringForAppUIAsync(), NotificationDuration.Short)
                    .SetStyle(NotificationStyle.Informative);
                
                toast.Show();
            }
        }

        private bool CheckIfAssetIsAReferenceOfOtherDownloadedLayoutAssets(string orgId, string projectId, string assetId)
        {
            List<AssetInfo> offlineAssetInfos = new List<AssetInfo>();
            StreamingUtils.FindAllOfflineAssets(ref offlineAssetInfos, out _);
                
            var layoutAssets = offlineAssetInfos.Where(x => ((OfflineAsset)x.Asset).OfflineAssetInfo.tags != null && ((OfflineAsset)x.Asset).OfflineAssetInfo.tags.Contains(StreamingUtils.LayoutTag))
                .Where(x => !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.organizationId, orgId) ||
                            !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.projectId, projectId) ||
                            !string.Equals(((OfflineAsset)x.Asset).OfflineAssetInfo.assetId, assetId))
                .ToList();
            
            foreach (var offlineAssetInfo in layoutAssets)
            {
                var hashFolderName = StreamingUtils.ReturnHashName(offlineAssetInfo.Asset);
                var matchingFolders = Directory.GetDirectories(StreamingUtils.LocalStreamingAssetPath, hashFolderName + "*");
                var layoutJsonPath = Path.Combine(matchingFolders.First(), StreamingUtils.LayoutJson);
                if (!File.Exists(layoutJsonPath))
                {
                    continue;
                }
                var json = File.ReadAllText(layoutJsonPath);
                var layoutJson = JsonConvert.DeserializeObject<LayoutJson>(json);
                foreach (var layoutModelEntity in layoutJson.LayoutModels)
                {
                    if(string.Equals(layoutModelEntity.orgID, orgId) && string.Equals(layoutModelEntity.projectID, projectId) && string.Equals(layoutModelEntity.assetID, assetId))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        
        private void OnDownloadButtonPress()
        {
            if (m_DownloadStreamingAssetButton.userData is not AssetInfo assetInfo) return;
            m_DownloadStreamingAssetButton.SetEnabled(false);
            if (AssetsInfoUIToolkitController.UpdateVersionVE.style.display == DisplayStyle.Flex)
            {
                AssetsInfoUIToolkitController.UpdateVersionButton.SetEnabled(false);
            }
            DownloadAsset(assetInfo);
        }
        
        private bool ContainsDownloadController(IAsset asset)
        {
            if(m_DownloadStreamingDataControllers == null) return false;
            foreach (var key in m_DownloadStreamingDataControllers.Keys)
            {
                if (string.Equals(key.Descriptor.AssetId.ToString(), asset.Descriptor.AssetId.ToString()) &&
                    string.Equals(key.Descriptor.ProjectId.ToString(), asset.Descriptor.ProjectId.ToString()) &&
                    string.Equals(key.Descriptor.OrganizationId.ToString(), asset.Descriptor.OrganizationId.ToString()))
                {
                    return true;
                }
            }
            return false;
        }
        
        private async void OnDownloadCacheFinished(AssetInfo assetInfo)
        {
            StreamingUtils.MakeTempFolderComplete(assetInfo.Asset);
            
            Refresh3DDSAssetUI(assetInfo, true);
            if(m_DownloadStreamingDataControllers.TryGetValue(assetInfo.Asset, out var downloadStreamingDataController))
            {
                downloadStreamingDataController.DownloadProgress -= OnDownloadProgress;
                m_DownloadStreamingDataControllers.Remove(assetInfo.Asset);
            }
            
            var toast = Toast.Build(SharedUIManager.Instance.AssetGridView, await m_Toast_FinishDownloadLocalizedString.GetTitleLocalizedStringForAppUIAsync(), NotificationDuration.Short)
                .SetStyle(NotificationStyle.Informative);
            
            var messageLabel = toast.view.Q<LocalizedTextElement>(UIUtility.k_ToastMessageName);
            messageLabel.variables = new object[]
            {
                new Dictionary<string, object>()
                {
                    { "name", assetInfo.Properties.Value.Name }
                }
            };

            toast.Show();

            if (!SharedUIManager.SelectedAsset.HasValue ||
                SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId != assetInfo.Asset.Descriptor.AssetId ||
                SharedUIManager.SelectedAsset.Value.Asset.Descriptor.ProjectDescriptor != assetInfo.Asset.Descriptor.ProjectDescriptor)
            {
                return;
            }

            //User can be reviewing a different version of the asset.
            m_DownloadStreamingAssetButton.HideProgress();
            m_DownloadProgress.style.display = DisplayStyle.None;
            ShowStreamingAssetDownload(SharedUIManager.SelectedAsset.Value);
        }
        
#endif
        
        private void OnDownloadProgress(IAsset asset, float progress)
        {
            if (!SharedUIManager.SelectedAsset.HasValue ||
                m_AssetInfoPanel == null ||
                (SharedUIManager.SelectedAsset.HasValue && SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId != asset.Descriptor.AssetId) ||
                 (SharedUIManager.SelectedAsset.HasValue && SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId == asset.Descriptor.AssetId
                                                         && SharedUIManager.SelectedAsset.Value.Asset.Descriptor.ProjectDescriptor != asset.Descriptor.ProjectDescriptor) ||
                 (m_AssetInfoPanel != null && m_AssetInfoPanel.style.display == DisplayStyle.None))
            {
                return;
            }
            m_DownloadStreamingAssetButton.style.display = DisplayStyle.Flex;
            m_DownloadStreamingAssetButton?.ShowProgress();
            m_DownloadProgress.value = Mathf.Min(progress, 1);
            if (AssetsInfoUIToolkitController.UpdateVersionVE.style.display == DisplayStyle.Flex)
            {
                AssetsInfoUIToolkitController.UpdateVersionButton.SetEnabled(false);
            }
        }
        
        private void CallbackAfterRemovedCache()
        {
            if (NetworkDetector.IsOffline) return;
            if(m_DownloadStreamingAssetButton == null) return;
            m_DownloadStreamingAssetButton.style.display = DisplayStyle.Flex;
            m_DownloadStreamingAssetButton.SetEnabled(!IdentityController.GuestMode);
            m_OffloadAssetButton.DisplayOff();
        }

        private int GetAssetIndex(List<AssetInfo> assetList, AssetInfo assetToDownload)
        {
            return assetList.FindIndex(x => x.Asset.Descriptor.AssetId == assetToDownload.Asset.Descriptor.AssetId &&
                                            x.Asset.Descriptor.ProjectDescriptor == assetToDownload.Asset.Descriptor.ProjectDescriptor);
        }
        
        private IconButton GetDirectDownloadButton(int index)
        {
            if (index < 0) return null;

            var name = SharedUIManager.ItemNameFromIndex(index);
            var assetItem = SharedUIManager.Instance.AssetGridView.Q(name);
            return assetItem?.Q<IconButton>(k_DirectDownload3DDSButtonName);
        }
        
        private void DisableDirectDownloadButton(IconButton button)
        {
            button?.SetEnabled(false);
        }
        
        private void DownloadAsset(AssetInfo assetToDownload)
        {
            SharedUIManager.Instance.AssetGridView.SetEnabled(false);
            var assetList = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
            if(assetList == null) return;
            var index = GetAssetIndex(assetList, assetToDownload);
            var directDownloadAssetButton = GetDirectDownloadButton(index);
            DisableDirectDownloadButton(directDownloadAssetButton);
            
            IDataset datasetToDownload = null;
            _ = GetRightDataset();
            return;

            async Task GetRightDataset()
            {
                if (assetToDownload.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag))
                {
                    datasetToDownload = await assetToDownload.Asset.GetSourceDatasetAsync(CancellationToken.None);
                }
                else
                {
                    var cacheConfigurations = assetToDownload.Asset.CacheConfiguration;
                    cacheConfigurations.DatasetCacheConfiguration = new DatasetCacheConfiguration()
                    {
                        CacheProperties = true
                    };
                    var newAssetWithCacheConfig = await assetToDownload.Asset.WithCacheConfigurationAsync(cacheConfigurations, CancellationToken.None);
                    var allDatasets = newAssetWithCacheConfig.ListDatasetsAsync(Range.All, CancellationToken.None);
                    await foreach (var dataset in allDatasets)
                    {
                        var datasetProperties = await dataset.GetPropertiesAsync(CancellationToken.None);
                        if (!datasetProperties.SystemTags.Contains(StreamingUtils.StreamableTag)) continue;
                        datasetToDownload = dataset;
                        break;
                    }
                }

                ShowDownloadModal();
            }
            
            async void ShowDownloadModal()
            {
                if (datasetToDownload == null)
                {
                    Debug.Log("No dataset found for asset " + assetToDownload.Asset.Descriptor.AssetId);
                    return;
                }
                var customDialog = new AlertDialog()
                {
                    title = await m_DownloadAssetTitleLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                    description = await m_DownloadAssetDescriptionLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                    variant = AlertSemantic.Confirmation
                };
                
                customDialog.SetPrimaryAction(95, await m_DownloadLocalizedString.GetTitleLocalizedStringForAppUIAsync(), PrimaryAction);
                
                customDialog.SetCancelAction(0, await m_CancelLocalizedString.GetTitleLocalizedStringForAppUIAsync());
                
                var modal = Modal.Build(SharedUIManager.Instance.AssetGridView, customDialog);
                modal.dismissed += OnModalDismissed;

                modal.Show();
            }

            async void PrimaryAction()
            {
                StreamingUtils.RemoveCache(assetToDownload.Asset, CallbackAfterRemovedCache);
                m_DownloadStreamingAssetButton?.SetEnabled(false);

                var toast = Toast.Build(SharedUIManager.Instance.AssetGridView, await m_Toast_DownloadingAssetLocalizedString.GetTitleLocalizedStringForAppUIAsync(), NotificationDuration.Short)
                    .SetStyle(NotificationStyle.Informative);

                toast.Show();
                    
                var downloadStreamingDataController = new DownloadStreamingDataController(assetToDownload, datasetToDownload);
                m_DownloadStreamingDataControllers ??= new Dictionary<IAsset, DownloadStreamingDataController>();
                m_DownloadStreamingDataControllers.TryAdd(assetToDownload.Asset, downloadStreamingDataController);
                downloadStreamingDataController.DownloadProgress += OnDownloadProgress;
            }
            
            void OnModalDismissed(Modal arg1, DismissType arg2)
            {
                arg1.dismissed -= OnModalDismissed;
                SharedUIManager.Instance.AssetGridView.SetEnabled(true);
                if (arg2 == DismissType.Manual)
                {
                    var assetList = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
                    if(assetList == null) return;
                    m_DownloadStreamingAssetButton?.SetEnabled(true);
                    directDownloadAssetButton?.SetEnabled(true);
                    if(AssetsInfoUIToolkitController.UpdateVersionVE.style.display == DisplayStyle.Flex &&
                       AssetsInfoUIToolkitController.UpdateVersionButton.parent.style.display == DisplayStyle.Flex)
                    {
                        AssetsInfoUIToolkitController.UpdateVersionButton.SetEnabled(true);
                    }
                }
            }
        }
        
        private void Refresh3DDSAssetUI(AssetInfo assetInfo, bool downloaded)
        {
            var assetsItem = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
            if (assetsItem == null) return;
            
            var index = GetAssetIndex(assetsItem, assetInfo);
            if (index == -1) return;
            
            var item = SharedUIManager.Instance.AssetGridView.Q(SharedUIManager.ItemNameFromIndex(index));
            if (item == null) return;
                
            var directDownloadAssetButton = item.Q<IconButton>(k_DirectDownload3DDSButtonName);
            
            UpdateButtonClassList(directDownloadAssetButton, assetInfo, downloaded);
        }
        
        private static bool IsVersionMismatch(AssetInfo assetInfo)
        {
            var assetsItem = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
            var assetFromSource = assetsItem?.FirstOrDefault(x => x.Asset.Descriptor.AssetId == assetInfo.Asset.Descriptor.AssetId
                                                                  && x.Asset.Descriptor.ProjectDescriptor == assetInfo.Asset.Descriptor.ProjectDescriptor);
            
            return assetFromSource != null && assetFromSource.Value.Properties.Value.FrozenSequenceNumber != assetInfo.Properties.Value.FrozenSequenceNumber;
        }
        
        private void UpdateButtonClassList(IconButton button, AssetInfo assetInfo, bool downloaded)
        {
            RemoveClass(button, "notDownloaded");
            RemoveClass(button, "incorrectVersion");
            RemoveClass(button, "downloaded");
            if (downloaded)
            {
                if (IsVersionMismatch(assetInfo))
                {
                    AddClass(button, "incorrectVersion");
                    button.SetEnabled(true);
                }
                else
                {
                    AddClass(button, "downloaded");
                }
            }
            else
            {
                button.SetEnabled(true);
                AddClass(button, "notDownloaded");
            }
            
            return;
            
            void RemoveClass(IconButton button, string className)
            {
                if (button.ClassListContains(className))
                {
                    button.RemoveFromClassList(className);
                }
            }

            void AddClass(IconButton button, string className)
            {
                if (!button.ClassListContains(className))
                {
                    button.AddToClassList(className);
                }
            }
        }

        private void RefreshUI()
        {
            if (!hasInitiated)
            {
                hasInitiated = true;
                m_AssetBar = m_StreamingAssetBarTemplate.Instantiate().Children().First();
                m_AssetInfoPanelTop.Add(m_AssetBar);

                if (m_IsStreamFunctionalityActive)
                {
                    ActivateStreamFunctionality();
                }
                
                m_CopyDeepLinkButton = m_AssetBar.Q<ActionButton>(k_CopyDeepLinkButtonName);
                m_CopyDeepLinkButton.clicked += OnCopyDeepLinkButtonPress;
                
                m_DownloadStreamingAssetButton = m_AssetBar.Q<ProgressActionButton>(k_DownloadStreamingAssetButtonName);
                m_DownloadProgress = m_DownloadStreamingAssetButton.Q<CircularProgress>();
                
                m_OffloadAssetButton = m_AssetBar.Q<ActionButton>(k_OffloadAssetButtonName);
                
#if !UNITY_WEBGL || UNITY_EDITOR
                m_OffloadAssetButton.clicked += OnRemoveCacheButtonPress;
                m_DownloadStreamingAssetButton.clicked += OnDownloadButtonPress;
#elif UNITY_WEBGL && !UNITY_EDITOR
                m_DownloadStreamingAssetButton.DisplayOff();
                m_DownloadStreamingAssetButton.HideProgress();
                m_DownloadProgress.DisplayOff();
#endif
            }

            var icon = m_DownloadStreamingAssetButton.Q<Icon>();
            icon.DisplayOn();

            m_StreamButton?.DisplayOff();

#if !UNITY_WEBGL || UNITY_EDITOR
            m_DownloadStreamingAssetButton?.HideProgress();
            m_DownloadStreamingAssetButton?.DisplayOff();
            m_OffloadAssetButton?.DisplayOff();
#endif
        }
    }
}
