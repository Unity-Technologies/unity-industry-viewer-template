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
#region ICollection
        private void OnCollectionSelected(IAssetCollection assetCollection)
        {
            if (SceneManager.GetActiveScene() == gameObject.scene)
            {
                SelectedCollection = assetCollection;
            }
            OnRequestAssets(false);
        }
#endregion

#region IAssetProject

        private void OnRequestAssetProjects(IOrganization organization, Action<IOrganization, List<AssetProjectInfo>> callback)
        {
            _ = GetProjects();
            return;

            async Task GetProjects()
            {
                m_ProjectCancellationTokenSource?.Cancel();
                m_ProjectCancellationTokenSource = new CancellationTokenSource();
                var localProjectCancellationTokenSource = m_ProjectCancellationTokenSource;

                var results = await GetAssetProjects(organization, localProjectCancellationTokenSource.Token);

                localProjectCancellationTokenSource.Token.ThrowIfCancellationRequested();

                if (SceneManager.GetActiveScene() == gameObject.scene)
                {
                    m_AllAssetProjects = results;
                }

                callback?.Invoke(organization, results);
            }
        }

        /// <summary>
        /// Retrieves a list of asset projects for the specified organization.
        /// </summary>
        /// <param name="selectedOrg">The organization for which to retrieve asset projects.</param>
        /// <param name="cancelationToken">Cancellation token to cancel the operation if needed.</param>
        /// <returns>A list of asset projects associated with the specified organization.</returns>
        private async Task<List<AssetProjectInfo>> GetAssetProjects(IOrganization selectedOrg, CancellationToken cancelationToken)
        {
            var tempAssetProjects = new List<AssetProjectInfo>();

            var orgID = selectedOrg.Id;
            
            AssetProjectCacheConfiguration cacheConfiguration = new AssetProjectCacheConfiguration()
            {
                CacheProperties = true,
            };

            var assetProjectsAsyncEnumerable = m_AssetRepository
                .QueryAssetProjects(orgID)
                .WithCacheConfiguration(cacheConfiguration)
                .ExecuteAsync(cancelationToken);

            await foreach (var assetProject in assetProjectsAsyncEnumerable)
            {
                var assetProjectProperties = await assetProject.GetPropertiesAsync(cancelationToken);
                tempAssetProjects.Add(new AssetProjectInfo()
                {
                    AssetProject = assetProject,
                    Properties = assetProjectProperties
                });

                cancelationToken.ThrowIfCancellationRequested();
            }

            return tempAssetProjects;
        }

        /// <summary>
        /// Handles the request to retrieve all collections for a specified asset project.
        /// Cancels any ongoing collection operations and initiates a new request.
        /// The collections are loaded asynchronously and the provided callback is invoked with the list of collections.
        /// </summary>
        /// <param name="assetProject">The asset project for which to retrieve collections.</param>
        /// <param name="collectionsLoaded">The callback to invoke with the list of collections.</param>
        private void OnGetAssetCollectionsForProject(AssetProjectInfo assetProject,
            Action<List<IAssetCollection>> collectionsLoaded)
        {
            if (collectionsLoaded != null)
            {
                _ = ListAllCollections();
            }
            
            OnRequestAssets(false);
            return;
            
            async Task ListAllCollections()
            {
                List<IAssetCollection> collections = new List<IAssetCollection>();
                
                m_CollectionCancellationTokenSource?.Cancel();
                m_CollectionCancellationTokenSource = new CancellationTokenSource();
                var localCollectionCancellationTokenSource = m_CollectionCancellationTokenSource;

                var collectionsEnumerable = assetProject.AssetProject.QueryCollections()
                    .ExecuteAsync(localCollectionCancellationTokenSource.Token);
                
                await foreach (var collection in collectionsEnumerable)
                {
                    localCollectionCancellationTokenSource.Token.ThrowIfCancellationRequested();
                    collections.Add(collection);
                }

                localCollectionCancellationTokenSource.Token.ThrowIfCancellationRequested();
                collectionsLoaded?.Invoke(collections);
            }
        }
        
        private void OnAssetProjectSelected(AssetProjectInfo? assetProject)
        {
            if (SceneManager.GetActiveScene() != gameObject.scene) return;
            SelectedAssetProject = assetProject;
            SelectedCollection = null;
        }
        
#endregion
    }
}
