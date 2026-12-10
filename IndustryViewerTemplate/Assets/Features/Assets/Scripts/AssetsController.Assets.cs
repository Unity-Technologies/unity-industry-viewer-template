using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unity.Cloud.Assets;
using Unity.Cloud.Common;
using Unity.Cloud.Identity;
using Unity.Industry.Viewer.Identity;
using Unity.Industry.Viewer.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.Industry.Viewer.Assets
{
    public partial class AssetsController
    {
#region IAsset

        private void OnGetLinkedProjects(AssetInfo assetInfo, Action<List<(string name, string id, bool source)>> callback)
        {
            if(m_AllAssetProjects == null || m_AllAssetProjects.Count == 0)
            {
                callback?.Invoke(null);
                return;
            }

            _ = GetProjects();
            return;

            async Task GetProjects()
            {
                List<(string name, string id, bool source)> linkedProjects = new List<(string name, string id, bool source)>();
                AssetProjectInfo? sourceProject =
                    m_AllAssetProjects.FirstOrDefault(x => x.AssetProject.Descriptor == assetInfo.Properties.Value.SourceProject);
                var assetRepository = PlatformServices.ActiveAssetRepository;
                if (sourceProject.HasValue)
                {
                    var assetProject =
                        await assetRepository.GetAssetProjectAsync(sourceProject.Value.AssetProject.Descriptor, CancellationToken.None);
                    if (assetProject != null)
                    {
                        var property = await assetProject.GetPropertiesAsync(CancellationToken.None);
                        linkedProjects.Add((property.Name, assetProject.Descriptor.ProjectId.ToString(), true));
                    }
                }
                
                foreach (var assetProject in assetInfo.Properties.Value.LinkedProjects.Where(x => x.ProjectId != assetInfo.Properties.Value.SourceProject.ProjectId))
                {
                    if (m_AllAssetProjects.All(x => x.AssetProject.Descriptor != assetProject)) continue;
                    var project = m_AllAssetProjects.FirstOrDefault(x => x.AssetProject.Descriptor == assetProject);
                    
                    var properties = await project.AssetProject.GetPropertiesAsync(CancellationToken.None);
                    
                    linkedProjects.Add((properties.Name, project.AssetProject.Descriptor.ProjectId.ToString(), false));
                }
            
                callback?.Invoke(linkedProjects);
            }
        }

        /// <summary>
        /// Checks if the specified asset project has write access for the given organization.
        /// </summary>
        /// <param name="org">The organization to check roles and permissions for.</param>
        /// <param name="assetProject">The asset project to check permissions against.</param>
        /// <param name="callback">The callback to invoke with the result of the permission check.</param>
        private void OnCheckAssetProjectHasWriteAccess(ProjectDescriptor projectDescriptor, Action<bool> callback)
        {
            // Write permission will always be true until we have a better way to check
            callback?.Invoke(true);
        }
        
        private void OnUpdateSortingType(SortingType type, string searchText)
        {
            if(m_SortingType == type) return;
            m_SortingType = type;
            OnRequestAssets(!SharedUIManager.AssetProjectInfo.HasValue, searchText);
        }
        
        private void OnParentVersionSelected(AssetInfo? parentAsset)
        {
            _selectedParentAsset = parentAsset;
        }
        
        /// <summary>
        /// Handles the request to retrieve all versions of a specified asset.
        /// </summary>
        /// <param name="asset">The asset for which to retrieve versions.</param>
        private void OnAssetVersionRequest(IAsset asset, Action<List<AssetInfo>> callback)
        {
            _ = GetAssetVersions();
            
            return;

            // Asynchronously retrieves all versions of the specified asset, ordered by version number in descending order.
            // Only includes versions that are in the Frozen state.
            async Task GetAssetVersions()
            {
                TaskUtils.CancelTokenSource(ref m_VersionQueryTokenSource);
                m_VersionQueryTokenSource = new CancellationTokenSource();
                var cancellationToken = m_VersionQueryTokenSource.Token;

                var assetProject = await m_AssetRepository.GetAssetProjectAsync(asset.Descriptor.ProjectDescriptor, cancellationToken);

                var searchFilter = new AssetSearchFilter();
                
                searchFilter.Include().State.WithValue(AssetState.Frozen);

                var cacheConfiguration = new AssetCacheConfiguration()
                {
                    CacheProperties = true,
                    CachePreviewUrl = true,
                };
                
                var query = assetProject.QueryAssetVersions(asset.Descriptor.AssetId)
                    .OrderBy("versionNumber", SortingOrder.Descending)
                    .SelectWhereMatchesFilter(searchFilter)
                    .WithCacheConfiguration(cacheConfiguration)
                    .ExecuteAsync(cancellationToken);

                List<AssetInfo> resultVersions = new List<AssetInfo>();
                await foreach (var version in query)
                {
                    var properties = await version.GetPropertiesAsync(cancellationToken);

                    if (cancellationToken.IsCancellationRequested) return;

                    resultVersions.Add(new AssetInfo()
                    {
                        Asset = version,
                        Properties = properties
                    });
                }

                callback?.Invoke(resultVersions);
            }
        }

        private class FileUploadingProgress : IProgress<HttpProgress>
        {
            AssetCreationParameters m_Parameters;
            IAsset m_Asset;

            public FileUploadingProgress(AssetCreationParameters parameters, IAsset asset)
            {
                m_Parameters = parameters;
                m_Asset = asset;
            }

            public void Report(HttpProgress value)
            {
                AssetCreationProgress?.Invoke(m_Parameters, m_Asset, value.UploadProgress, null, null);
            }
        }

        // Handles the creation of a new asset, including uploading associated files and freezing the asset.
        // The method first creates the asset, then uploads each file to the asset's dataset, and finally freezes the asset.
        // Progress of the asset creation is reported through the AssetCreationProgress event.
        private void OnAssetCreation(AssetCreationParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));

            var cancellationTokenSource = new CancellationTokenSource();
            AssetCreationProgress?.Invoke(parameters, null, null, null, cancellationTokenSource);
            _ = CreateAsset(cancellationTokenSource.Token);
            return;
            
            async Task CreateAsset(CancellationToken cancellationToken)
            {
                /*Debug.Log($"Asset Creation: {parameters.Organization.Name}\\{parameters.Project.Name}\\{parameters.Collection?.Descriptor.Path}\\{parameters.AssetName}" +
                    $" - {parameters.AssetType} - {parameters.AssetDescription}");*/

                IAsset newAsset = null;

                try
                {
                    var newAssetCreation = new AssetCreation(parameters.AssetName)
                    {
                        Description = parameters.AssetDescription,
                        Type = parameters.AssetType,
                        Tags = parameters.Tags
                    };

                    if (parameters.Collection != null)
                    {
                        newAssetCreation.Collections = new List<CollectionPath>() { parameters.Collection.Descriptor.Path };
                    }

                    newAsset = await parameters.Project.CreateAssetAsync(newAssetCreation, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (newAsset == null)
                    {
                        //Debug.LogError($"Asset Creation: failed to create asset '{parameters.AssetName}' in project '{parameters.Project.Name}'.");
                        AssetCreationProgress?.Invoke(parameters, null, null, "Failed to create asset", null);
                        return;
                    }

                    if (string.IsNullOrEmpty(parameters.FileName))
                    {
                        if (parameters.DoVersionFreeze)
                        {
                            await WaitToFreeze(newAsset, AssetFreezeOperation.WaitOnTransformations, cancellationToken);
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        AssetCreationProgress?.Invoke(parameters, newAsset, 1f, null, null);
                        return;
                    }

                    // this will tell tracking that asset is created and next step is file uploading
                    AssetCreationProgress?.Invoke(parameters, newAsset, null, null, null);

                    var sourceDataset = await newAsset.GetSourceDatasetAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (sourceDataset == null)
                    {
                        //Debug.LogError($"Asset Creation: source dataset not found for created asset '{newAsset.Name}'.");
                        AssetCreationProgress?.Invoke(parameters, newAsset, null, "Source dataset not found", null);
                        return;
                    }

                    var filepath = Path.GetFileName(parameters.FileName);
                    var fileCreation = new FileCreation(filepath)
                    {
                        Path = filepath,
                        Description = "",
                        Tags = new List<string>() { parameters.AssetType.GetValueAsString() }
                    };

                    await using (var fileStream = File.OpenRead(parameters.FileName))
                    {
                        await sourceDataset.UploadFileAsync(fileCreation, fileStream, new FileUploadingProgress(parameters, newAsset), cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (parameters.DoVersionFreeze)
                    {
                        await WaitToFreeze(newAsset, AssetFreezeOperation.WaitOnTransformations, cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }
                catch (OperationCanceledException)
                {
                    Debug.Log($"Asset Creation: asset creation Task for '{parameters.AssetName}' was canceled.");
                    AssetCreationProgress?.Invoke(parameters, newAsset, null, "Operation canceled", null);
                    return;
                }
                catch (Exception exception)
                {
                    Debug.LogError($"Asset Creation: exception in asset '{parameters.AssetName}' creation Task: {exception}");
                    AssetCreationProgress?.Invoke(parameters, newAsset, null, exception.Message, null);
                    return;
                }

                AssetCreationProgress?.Invoke(parameters, newAsset, 1f, null, null);
            }

            async Task WaitToFreeze(IAsset newAsset, AssetFreezeOperation operation, CancellationToken cancellationToken)
            {
                IAssetFreeze newAssetFreeze = new AssetFreeze("Initial Version")
                {
                    Operation = operation
                };

                Debug.Log("Asset Creation: freezing asset...");
                await newAsset.FreezeAsync(newAssetFreeze, cancellationToken);
            }
        }

        private void OnAssetDeselected()
        {
            _selectedAsset = null;
            _selectedParentAsset = null;
            _newerVersionAsset = null;

            CancelVersionChecking();
        }

        /// <summary>
        /// Handles the search for assets based on the provided asset name.
        /// Cancels any ongoing asset repository operations and initiates a new search.
        /// The search results are filtered by the asset name and the selected project and collection.
        /// </summary>
        /// <param name="assetName">The name of the asset to search for.</param>
        private void OnAssetSearch(string assetName)
        {
            _ = RequestAssetsAsync(!SharedUIManager.AssetProjectInfo.HasValue, assetName);
        }

        private void OnAssetSelected(AssetInfo asset)
        {
            _selectedAsset = asset;
            if (_selectedParentAsset.HasValue)
            {
                
                if (_selectedParentAsset.Value.Asset.Descriptor.OrganizationId != asset.Asset.Descriptor.OrganizationId ||
                    _selectedParentAsset.Value.Asset.Descriptor.ProjectId != asset.Asset.Descriptor.ProjectId ||
                    _selectedParentAsset.Value.Asset.Descriptor.AssetId != asset.Asset.Descriptor.AssetId)
                {
                    _selectedParentAsset = null;
                }
            } else
            {
                _selectedParentAsset = null;
            }
            _newerVersionAsset = null;
            CancelVersionChecking();
            m_VersionCheckCoroutine = StartCoroutine(StartVersionChecking());
        }

        private IEnumerator StartVersionChecking()
        {
            while (true)
            {
                if (_selectedAsset == null)
                {
                    yield break;
                }

                yield return new WaitForSeconds(m_VersionCheckInterval);

                var versionCheckTask = CheckAssetVersionsAsync();
                yield return new WaitUntil(() => versionCheckTask.IsCompleted);
                if (versionCheckTask.Exception != null)
                {
                    Debug.LogError(versionCheckTask.Exception);
                }
            }
        }

        private async Task CheckAssetVersionsAsync()
        {
            TaskUtils.CancelTokenSource(ref m_VersionCheckerTokenSource);

            var assetNullable = _selectedAsset;
            if (assetNullable == null || !IsCheckingForNewVersionEnabled) return;
            var selectedAsset = assetNullable.Value;

            var newSource = new CancellationTokenSource();
            var cancellationToken = newSource.Token;
            m_VersionCheckerTokenSource = newSource;

            var currentAssetVersion = selectedAsset.Properties.Value.FrozenSequenceNumber;
            
            var assetProject = await m_AssetRepository.GetAssetProjectAsync(
                selectedAsset.Asset.Descriptor.ProjectDescriptor,
                cancellationToken);

            if(cancellationToken.IsCancellationRequested || !IsCheckingForNewVersionEnabled) return;

            var latestVersion = await assetProject.GetAssetWithLatestVersionAsync(
                selectedAsset.Asset.Descriptor.AssetId,
                cancellationToken);

            if (cancellationToken.IsCancellationRequested || !IsCheckingForNewVersionEnabled) return;

            var latestVersionAssetProperty = await latestVersion.GetPropertiesAsync(cancellationToken);

            if (cancellationToken.IsCancellationRequested || !IsCheckingForNewVersionEnabled) return;

            if (latestVersionAssetProperty.FrozenSequenceNumber > currentAssetVersion)
            {
                _newerVersionAsset = new AssetInfo()
                {
                    Asset = latestVersion,
                    Properties = latestVersionAssetProperty
                };

                NewVersionAvailable?.Invoke(_newerVersionAsset.Value);
            }
        }
        
        /// <summary>
        /// Handles the request to load assets based on the specified criteria.
        /// Cancels any ongoing asset repository operations and initiates a new request.
        /// The assets are filtered and ordered based on the provided parameters.
        /// </summary>
        /// <param name="allAssets">If true, loads all assets; otherwise, loads assets based on the selected project and collection.</param>
        private void OnRequestAssets(bool allAssets, string searchText = "")
        {
            _ = RequestAssetsAsync(allAssets, searchText);
        }
        
        private async Task RequestAssetsAsync(bool allAssets, string assetName)
        {
            m_AssetRepositoryCancellationTokenSource?.Cancel();
            IAsyncEnumerable<IAsset> assets = null;
            
            m_AssetRepositoryCancellationTokenSource = new CancellationTokenSource();
            var localAssetRepositoryCancellationTokenSource = m_AssetRepositoryCancellationTokenSource;

            var searchFilter = new AssetSearchFilter();
            
            if (!string.IsNullOrEmpty(assetName))
            {
                searchFilter.Include().Name.WithValue(new StringPredicate(assetName, StringSearchOption.Wildcard));
            }

            searchFilter.Any().Datasets.SystemTags.WithValue("Streamable");
            searchFilter.Any().Tags.WithValue("Layout");

            var cacheConfiguration = new AssetCacheConfiguration()
            {
                CacheProperties = true,
                CachePreviewUrl = true
            };

            SortingOrder sortingOrder = m_SortingType == SortingType.Upload_date || m_SortingType == SortingType.Last_modified? SortingOrder.Descending : SortingOrder.Ascending;
            IAssetProject assetProject = null;
            CollectionDescriptor? assetCollectionDescriptor = null;
            switch (allAssets)
            {
                case true:
                {
                    if (SceneManager.GetActiveScene() == gameObject.scene)
                    {
                        SelectedCollection = null;
                        SelectedAssetProject = null;
                    }

                    m_AllAssetProjects = await GetAssetProjects(SharedUIManager.Organization, localAssetRepositoryCancellationTokenSource.Token);

                    assets = m_AssetRepository.QueryAssets(m_AllAssetProjects.Select(p => p.AssetProject.Descriptor))
                        .SelectWhereMatchesFilter(searchFilter).OrderBy(m_SortingType.GetPropertyName(), sortingOrder)
                        .WithCacheConfiguration(cacheConfiguration)
                        .ExecuteAsync(localAssetRepositoryCancellationTokenSource.Token);
                    break;
                }
                case false when SharedUIManager.AssetProjectInfo.HasValue && SharedUIManager.AssetCollection == null:
                {
                    assetProject = SharedUIManager.AssetProjectInfo.Value.AssetProject;
                    assets = assetProject.QueryAssets().SelectWhereMatchesFilter(searchFilter)
                        .OrderBy(m_SortingType.GetPropertyName(), sortingOrder)
                        .WithCacheConfiguration(cacheConfiguration)
                        .ExecuteAsync(localAssetRepositoryCancellationTokenSource.Token);
                    break;
                }
                case false when SharedUIManager.AssetProjectInfo.HasValue && SharedUIManager.AssetCollection != null:
                {
                    assetProject = SharedUIManager.AssetProjectInfo.Value.AssetProject;
                    assetCollectionDescriptor = SharedUIManager.AssetCollection.Descriptor;
                    searchFilter.Collections.WhereContains(assetCollectionDescriptor.Value.Path);
                    assets = assetProject.QueryAssets().SelectWhereMatchesFilter(searchFilter)
                        .OrderBy(m_SortingType.GetPropertyName(), sortingOrder)
                        .WithCacheConfiguration(cacheConfiguration)
                        .ExecuteAsync(localAssetRepositoryCancellationTokenSource.Token);
                    break;
                }
            }

            if (localAssetRepositoryCancellationTokenSource.IsCancellationRequested) return;

            List<AssetInfo> assetsToBatchProcess = new List<AssetInfo>();
            int count = 0;

            if (assets != null)
            {
                await foreach (var asset in assets)
                {
                    if (localAssetRepositoryCancellationTokenSource.IsCancellationRequested) return;
                    count++;
                    var assetProperty = await asset.GetPropertiesAsync(localAssetRepositoryCancellationTokenSource.Token);
                    assetsToBatchProcess.Add(new AssetInfo()
                    {
                        Asset = asset,
                        Properties = assetProperty
                    });
                    if (localAssetRepositoryCancellationTokenSource.IsCancellationRequested)
                    {
                        return;
                    }
                    if (count % 98 == 0) AssetsLoaded?.Invoke(assetsToBatchProcess);
                    }
                if (localAssetRepositoryCancellationTokenSource.IsCancellationRequested) return;
                AssetsLoaded?.Invoke(assetsToBatchProcess.Count == 0 ? null : assetsToBatchProcess);
            }

            AllAssetsLoaded?.Invoke(assetProject, assetCollectionDescriptor);
        }

#endregion
    }
}
