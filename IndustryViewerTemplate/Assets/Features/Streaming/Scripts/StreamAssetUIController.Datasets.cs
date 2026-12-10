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
        private void OnParentAssetSelected(AssetInfo? assetInfo)
        {
            if (assetInfo == null)
            {
                return;
            }

            AssetSelected(assetInfo.Value);
        }
        
        private void AssetSelected(AssetInfo assetInfo)
        {
            if (assetInfo.Asset == null
                || (m_currentOpenedAsset != null && assetInfo.Asset.Descriptor == m_currentOpenedAsset.Descriptor))
            {
                return;
            }

            m_currentOpenedAsset = assetInfo.Asset;
            RefreshUI();

            if (assetInfo.Asset is OfflineAsset offlineAsset)
            {
                var hashFolderName = StreamingUtils.ReturnHashName(assetInfo.Asset);
                var matchingFolders = Directory.GetDirectories(StreamingUtils.LocalStreamingAssetPath, hashFolderName + "*");
                if(matchingFolders.Length == 0) return;
                if (matchingFolders.All(x => new DirectoryInfo(x).Name.Contains("_temp")))
                {
                    return;
                }
                
                var folder = matchingFolders.FirstOrDefault(x => (new DirectoryInfo(x).Name).Contains("_temp") == false);
                if (folder == null) return;
                
                m_OffloadAssetButton.SetEnabled(true);
                m_OffloadAssetButton.DisplayOn();

                if (offlineAsset.OfflineAssetInfo.layout)
                {
                    var layoutJson = Path.Combine(folder, StreamingUtils.LayoutJson);
                    if (File.Exists(layoutJson))
                    {
                        ShowAndEnableStreamLayoutButton();
                    }
                }
                else
                {
                    var titleJson = Path.Combine(folder, StreamingUtils.TilesetJson);
                    if (File.Exists(titleJson))
                    {
                        ShowAndEnableStreamButton();
                    }
                }
                return;
            }

            if (assetInfo.Properties.Value.IsLayout())
            {
                ShowAndEnableStreamLayoutButton();
#if !UNITY_WEBGL || UNITY_EDITOR
                _ = GetSourceDataset(assetInfo);
#endif
                return;
            }

            m_StreamingDataset = null;
            _ = ProcessDatasets(assetInfo);
        }
        
#if !UNITY_WEBGL || UNITY_EDITOR
        private async Task GetSourceDataset(AssetInfo assetInfo)
        {
            m_SourceDataSet = await assetInfo.Asset.GetSourceDatasetAsync(CancellationToken.None);
            ShowStreamingAssetDownload(assetInfo);
        }
#endif

        private static async IAsyncEnumerable<(IDataset dataset, DatasetProperties properties)> GetAllDatasetsAndProperties(AssetInfo assetInfo)
        {
            var cacheConfigurations = assetInfo.Asset.CacheConfiguration;
            cacheConfigurations.DatasetCacheConfiguration = new DatasetCacheConfiguration()
            {
                CacheProperties = true
            };

            var newAssetWithCacheConfig = await assetInfo.Asset.WithCacheConfigurationAsync(cacheConfigurations, CancellationToken.None);
            var listOfDatasets = newAssetWithCacheConfig.ListDatasetsAsync(Range.All, CancellationToken.None);

            await foreach (var dataset in listOfDatasets)
            {
                yield return (dataset, await dataset.GetPropertiesAsync(CancellationToken.None));
            }
        }

        private static async Task<IDataset> GetStreamableDataset(AssetInfo assetInfo)
        {
            await foreach (var datasetAndProperties in GetAllDatasetsAndProperties(assetInfo))
            {
                if (datasetAndProperties.properties.IsStreamable())
                {
                    return datasetAndProperties.dataset;
                }
            }

            return null;
        }

        public static async Task<bool> HasStreamableDataset(AssetInfo assetInfo)
        {
            return await GetStreamableDataset(assetInfo) != null;
        }

        private async Task ProcessDatasets(AssetInfo assetInfo)
        {
            bool hasStreamableDataset = false;
            IDataset sourceDataset = null;
            IDataset previewDataset = null;

            await foreach (var datasetAndProperties in GetAllDatasetsAndProperties(assetInfo))
            {
                var datasetProperties = datasetAndProperties.properties;

                if (datasetProperties.IsSource())
                {
                    sourceDataset = datasetAndProperties.dataset;
                }
                else if (datasetProperties.IsPreview())
                {
                    previewDataset = datasetAndProperties.dataset;
                }
                else if (datasetProperties.IsStreamable())
                {
                    m_StreamingDataset = datasetAndProperties.dataset;
                    hasStreamableDataset = true;
                }

                if (hasStreamableDataset && sourceDataset != null && previewDataset != null)
                {
                    break;
                }
            }

            if (hasStreamableDataset)
            {
                ShowAndEnableStreamButton();
            }

#if !UNITY_WEBGL || UNITY_EDITOR
            ShowStreamingAssetDownload(assetInfo);
#endif
            
            if(hasStreamableDataset) return;

            //If there is no 3DDS transformation, then trigger 3DDS transformation
            /*if (sourceDataset != null)
            {
                bool hasIn3DdsTransformation = false;
                IAsyncEnumerable<ITransformation> transformations = sourceDataset.ListTransformationsAsync(Range.All, CancellationToken.None);
                await foreach(var transformation in transformations)
                {
                    if (transformation.Status is TransformationStatus.Pending or TransformationStatus.Running &&
                        transformation.WorkflowType == WorkflowType.Data_Streaming)
                    {
                        hasIn3DdsTransformation = true;
                        return;
                    }
                }

                if (hasIn3DdsTransformation)
                {
                    //Show("Transformation is already in progress");
                }
                else
                {
                    Debug.Log("Triggering 3DDS Transformation");
                    AssetsController.Trigger3DDSTransformation.Invoke(asset, b =>
                    {
                        Debug.Log("Done " + b);
                    });
                }
            }*/
            
//#if UNITY_WEBGL && !UNITY_EDITOR
            return;
//#endif
            
            if (sourceDataset != null)
            {
                var hasGLB = await StreamingUtils.HasGLBFile(sourceDataset);
                if (hasGLB)
                {
#if !UNITY_WEBGL || UNITY_EDITOR
                    ShowStreamingAssetDownload(assetInfo);
#endif
                    return;
                }
            }
            
            if (previewDataset != null)
            {
                var hasGLB = await StreamingUtils.HasGLBFile(previewDataset);
                if (hasGLB)
                {
#if !UNITY_WEBGL || UNITY_EDITOR
                    ShowStreamingAssetDownload(assetInfo);
#endif
                    return;
                }
            }
            return;
        }

        private async void ShowAndEnableStreamButton()
        {
            if (m_StreamButton == null) return;

            m_StreamButton.DisplayOn();
            m_StreamButton.label = await m_StreamLocalizedString.GetTitleLocalizedStringForAppUIAsync();
            m_StreamButton.SetEnabled(true);
        }

        private async void ShowAndEnableStreamLayoutButton()
        {
            if (m_StreamButton == null) return;

            m_StreamButton.DisplayOn();
            m_StreamButton.label = await m_LoadLayoutLocalizedString.GetTitleLocalizedStringForAppUIAsync();
            m_StreamButton.SetEnabled(true);
        }
    }
}
