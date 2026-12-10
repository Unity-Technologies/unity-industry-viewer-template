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
        private void OnCopyDeepLinkButtonPress()
        {
            DeepLinkCreationHandler?.Invoke(m_CopyDeepLinkButton);
        }

        private void DirectStreamAsset(AssetInfo assetInfo)
        {
            if (m_DirectStreamAssetModal != null)
            {
                return;
            }

            var directionStreamPopup = m_DirectStreamAssetModalTemplate.Instantiate().Children().First();
            
            m_DirectStreamAssetModal = Modal.Build(SharedUIManager.Instance.AssetGridView, directionStreamPopup);
            m_DirectStreamAssetModal.dismissed += ModalOndismissed;
            m_DirectStreamAssetModal.shown += DirectStreamAssetModalOnShown;
            
            m_DirectStreamAssetModal.Show();
            return;
            
            async void DirectStreamAssetModalOnShown(Modal obj)
            {
                m_DirectStreamAssetModal.shown -= DirectStreamAssetModalOnShown;
                var closeButton = obj.contentView.Q<IconButton>();
                closeButton.clicked += () =>
                {
                    m_DirectStreamAssetModal.Dismiss();
                };

                var verBox = obj.contentView.Q<Text>(k_VerBoxName);
                
                var assetLabel = obj.contentView.Q<Text>("Asset-Label");

                var versionDropdown = obj.contentView.Q<Dropdown>();
                versionDropdown.bindItem = DirectStreamDropdownBindItem;
                versionDropdown.bindTitle = DirectStreamDropdownBindTitle;
                var isLayout = false;
                
                var actionButton = obj.contentView.Q<ActionButton>();
                
                versionDropdown.SetEnabled(false);
                
                if (assetInfo.Asset is OfflineAsset offlineAsset)
                {
                    isLayout = offlineAsset.OfflineAssetInfo.layout;
                    assetLabel.text = offlineAsset.OfflineAssetInfo.assetName;
                    versionDropdown.sourceItems = new List<AssetInfo>() { assetInfo };
                    versionDropdown.SetValueWithoutNotify(new int[] {0});
                    verBox.text = $"Ver. {offlineAsset.OfflineAssetInfo.assetVersion}";
                    actionButton.SetEnabled(true);
                }
                else
                {
                    assetLabel.text = assetInfo.Properties.Value.Name;
                    verBox.text = $"Ver. {assetInfo.Properties.Value.FrozenSequenceNumber}";
                    isLayout = assetInfo.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag);
                    AssetsController.AssetVersionRequest.Invoke(assetInfo.Asset, OnAssetVersionsLoaded);
                    if (!isLayout)
                    {
                        _ = CheckStreamableDataset(assetInfo);
                    }
                    actionButton.SetEnabled(isLayout);
                }
                
                actionButton.label =
                    isLayout
                        ? await m_LoadLayoutLocalizedString.GetTitleLocalizedStringForAppUIAsync()
                        : await m_StreamLocalizedString.GetTitleLocalizedStringForAppUIAsync();
                
                actionButton.clicked += () =>
                {
                    var assets = versionDropdown.sourceItems as List<AssetInfo>;
                    if (assets == null || assets.Count == 0)
                    {
                        return;
                    }
                    if (versionDropdown.value == null || !versionDropdown.value.Any())
                    {
                        return;
                    }
                    var selectedIndex = versionDropdown.value.First();
                    if (selectedIndex < 0 || selectedIndex >= assets.Count)
                    {
                        return;
                    }
                    var asset = assets[selectedIndex];
                    if (asset.Asset is not OfflineAsset)
                    {
                        if (selectedIndex != 0)
                        {
                            AssetsController.ParentAssetSelected?.Invoke(assets[0]);
                        }
                        AssetsController.AssetSelected?.Invoke(asset);
                    }
                    StreamAsset(asset);
                    m_DirectStreamAssetModal.Dismiss();
                };
                
                async void DirectStreamDropdownBindItem(DropdownItem arg1, int arg2)
                {
                    var assets = versionDropdown.sourceItems as List<AssetInfo>;
                    if (assets == null || assets.Count == 0)
                    {
                        return;
                    }
                    if (arg2 < 0 || arg2 >= assets.Count)
                    {
                        return;
                    }
                    
                    var asset = assets[arg2];
                    
                    int verNum = 0;
                    
                    if(asset.Asset is OfflineAsset offlineAsset)
                    {
                        verNum = offlineAsset.OfflineAssetInfo.assetVersion;
                    }
                    else
                    {
                        verNum = asset.Properties.Value.FrozenSequenceNumber;
                    }
            
                    var text = arg1.Q<LocalizedTextElement>();
                    text.text = $"@{k_AssetLocalisedTable}:{k_VersionKey}";

                    text.variables = new object[]
                    {
                        new Dictionary<string, object>()
                        {
                            { "num", verNum }
                        }
                    };
                }
                
                void DirectStreamDropdownBindTitle(DropdownItem arg1, IEnumerable<int> arg2)
                {
                    if(arg2 == null || !arg2.Any())
                    {
                        //arg1.label = versionDropdown.defaultMessage;
                        return;
                    }
                    DirectStreamDropdownBindItem(arg1, arg2.First());
                }
                
                void OnAssetVersionsLoaded(List<AssetInfo> assetInfos)
                {
                    versionDropdown.SetEnabled(true);
                    versionDropdown.sourceItems = assetInfos;
                    if (SharedUIManager.SelectedAsset.HasValue && IsSameAssetButDifferentVersion(SharedUIManager.SelectedAsset.Value, assetInfo))
                    {
                        var assetId = SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetId;
                        var assetVersionId = SharedUIManager.SelectedAsset.Value.Asset.Descriptor.AssetVersion;
                        var selectedIndex = assetInfos.FindIndex(x => x.Asset.Descriptor.AssetId == assetId &&
                                                                     x.Asset.Descriptor.AssetVersion == assetVersionId);
                        versionDropdown.SetValueWithoutNotify(selectedIndex >= 0
                            ? new int[] { selectedIndex }
                            : new int[] { 0 });
                        verBox.text = $"Ver.{SharedUIManager.SelectedAsset.Value.Properties.Value.FrozenSequenceNumber}";
                    }
                    else
                    {
                        versionDropdown.SetValueWithoutNotify(new int[] {0});
                    }
                    
                    versionDropdown.RegisterValueChangedCallback(OnDirectStreamDropdownValueChanged);
                }

                _ = TextureDownload.DownloadThumbnail(assetInfo.Asset, OnTextureDownloadedForDirectStream);
            }
            
            async Task CheckStreamableDataset(AssetInfo assetInfo)
            {
                var hasStreamableDataset = await HasStreamableDataset(assetInfo);
                var actionButton = m_DirectStreamAssetModal.contentView.Q<ActionButton>();
                actionButton.SetEnabled(hasStreamableDataset);
                if (!actionButton.enabledSelf)
                {
                    actionButton.tooltip = await m_StreamingDataNotAvailableLocalizedString.GetTitleLocalizedStringForAppUIAsync();
                }
            }
            
            void OnDirectStreamDropdownValueChanged(ChangeEvent<IEnumerable<int>> evt)
            {
                if (evt.newValue == null || !evt.newValue.Any())
                {
                    return;
                }
                var versionDropdown = m_DirectStreamAssetModal.contentView.Q<Dropdown>();
                var assets = versionDropdown.sourceItems as List<AssetInfo>;
                if (assets == null || assets.Count == 0)
                {
                    return;
                }
                
                var selectedIndex = evt.newValue.First();
                if (selectedIndex < 0 || selectedIndex >= assets.Count)
                {
                    return;
                }
                
                
                var selectedAsset = assets[selectedIndex];
                var verBox = m_DirectStreamAssetModal.contentView.Q<Text>(k_VerBoxName);
                
                verBox.text = $"Ver.{selectedAsset.Properties.Value.FrozenSequenceNumber}";
                
                var actionButton = m_DirectStreamAssetModal.contentView.Q<ActionButton>();
                
                var isLayout = assetInfo.Properties.Value.Tags.Contains(StreamingUtils.LayoutTag);
                if (isLayout)
                {
                    actionButton.SetEnabled(true);
                }
                else
                {
                    actionButton.SetEnabled(false);
                    _ = CheckStreamableDataset(selectedAsset);
                }
                
                _ = TextureDownload.DownloadThumbnail(selectedAsset.Asset, OnTextureDownloadedForDirectStream);
            }
            
            void OnTextureDownloadedForDirectStream(Texture2D texture2D)
            {
                var image = m_DirectStreamAssetModal.contentView.Q<VisualElement>("Popup-Image");
                if (texture2D != null)
                {
                    image.style.backgroundImage = texture2D;
                }
            }
            
            void ModalOndismissed(Modal arg1, DismissType arg2)
            {
                arg1.dismissed -= ModalOndismissed;
                var versionDropdown = arg1.contentView.Q<Dropdown>();
                versionDropdown.UnregisterValueChangedCallback(OnDirectStreamDropdownValueChanged);
                if (arg2 == DismissType.Manual)
                {
                    var assetsItemSource = SharedUIManager.Instance.AssetGridView.itemsSource as List<AssetInfo>;
                    if (assetsItemSource == null) return;
                    
                    var index = GetAssetIndex(assetsItemSource, assetInfo);
                    if (index < 0) return;
                    
                    var item = SharedUIManager.Instance.AssetGridView.Q(SharedUIManager.ItemNameFromIndex(index));
                    if (item == null) return;
                    
                    var directStreamAssetButton = item.Q<ActionButton>(k_3DDSButtonName);
                    directStreamAssetButton?.SetEnabled(true);
                }

                m_DirectStreamAssetModal = null;
            }
        }
        
        private void StreamAsset()
        {
            StreamAsset(SharedUIManager.SelectedAsset);
        }

        
        private async void StreamAsset(AssetInfo? assetInfo)
        {
            if (!assetInfo.HasValue || m_TopActionModal != null || !m_IsStreamFunctionalityActive)
            {
                return;
            }
            
#if !UNITY_WEBGL || UNITY_EDITOR
            if (assetInfo.Value.Asset is not OfflineAsset)
            {
                bool hasLocalData = StreamingUtils.CheckHasLocalAsset(assetInfo.Value.Asset, true, out var ver);

                if (hasLocalData)
                {
                    var dialog = new AlertDialog()
                    {
                        title = await m_PickDataTitleLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                        description = await m_PickDataDescriptionLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                        variant = AlertSemantic.Default
                    };
                    
                    dialog.SetPrimaryAction(94, await m_CloudLocalizedString.GetTitleLocalizedStringForAppUIAsync(), StartStreamingScene);

                    dialog.primaryButton.leadingIcon = "broadcast";
                    
                    dialog.SetSecondaryAction(93, await m_LocalLocalizedString.GetTitleLocalizedStringForAppUIAsync(), () =>
                    {
                        var offlineAsset =
                            StreamingUtils.ReturnOfflineAssetInfo(assetInfo.Value.Asset);
                        StreamingModelController.StreamingAsset = new AssetInfo()
                        {
                            Asset = offlineAsset,
                            Properties = null
                        };
                        MainSceneController.StartStreaming?.Invoke();
                    });
                    
                    dialog.SetCancelAction(0, await m_CancelLocalizedString.GetTitleLocalizedStringForAppUIAsync());
                    m_TopActionModal = Modal.Build(m_StreamButton, dialog);
                    
                    m_TopActionModal.dismissed += TopActionModalOnDismissed;

                    m_TopActionModal.Show();
                }
                else
                {
                    StartStreamingScene();
                }
            }
            else
            {
                StartStreamingScene();
            }
#else
            StartStreamingScene();
#endif

            void StartStreamingScene()
            {
                StreamingModelController.StreamingAsset = assetInfo.Value;
                MainSceneController.StartStreaming?.Invoke();
            }
            
            void TopActionModalOnDismissed(Modal arg1, DismissType arg2)
            {
                m_TopActionModal.dismissed -= TopActionModalOnDismissed;
                m_TopActionModal = null;
            }
        }
        
        public static bool IsSameAssetButDifferentVersion(AssetInfo a, AssetInfo b)
        {
            if (a.Asset.Descriptor.AssetId == b.Asset.Descriptor.AssetId
                && a.Asset.Descriptor.ProjectId == b.Asset.Descriptor.ProjectId
                && a.Asset.Descriptor.OrganizationId == b.Asset.Descriptor.OrganizationId)
            {
                return true;
            }

            return false;
        }
    }
}
