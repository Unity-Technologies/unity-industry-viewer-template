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
    // This script is the main controller for managing assets in the Unity Cloud environment.
    // It handles various operations related to organizations, asset projects, collections, assets, datasets, and files.
    // The script uses Unity's MonoBehaviour and integrates with Unity Cloud services for asset management.
    public partial class AssetsController : MonoBehaviour
    {
        public class AssetCreationParameters
        {
            public IOrganization Organization;
            public IAssetProject Project;
            public IAssetCollection Collection;

            public string AssetName;
            public string AssetDescription;
            public AssetType AssetType;
            public List<string> Tags;
            public string FileName;

            public bool DoVersionFreeze;
        }

        private AuthenticationState m_AuthenticationState;
        
#region Organizations
        // Manages organizations, including loading and selecting organizations.
        // Handles organization-related events and actions.
        List<IOrganization> m_AllOrganizations;
        public static IOrganization SelectedOrganization;
        public static Action<Action<List<IOrganization>>> RequestOrganizations;
        public static event Action<List<IOrganization>> OrganizationsLoaded;
        private CancellationTokenSource m_OrganizationCancellationTokenSource;
#endregion
        
#region AssetProject
        // Manages asset projects, including loading and selecting asset projects.
        // Handles asset project-related events and actions.
        List<AssetProjectInfo> m_AllAssetProjects = new();
        public static AssetProjectInfo? SelectedAssetProject;
        public static Action<IOrganization, Action<IOrganization, List<AssetProjectInfo>>> RequestAssetProjects;
        private CancellationTokenSource m_ProjectCancellationTokenSource;
#endregion


        // Manages asset collections, including loading and selecting asset collections.
        // Handles asset collection-related events and actions.
        #region Collection
        public static IAssetCollection SelectedCollection;
        public static Action<AssetProjectInfo, Action<List<IAssetCollection>>> GetAssetCollectionsForProject;
        private CancellationTokenSource m_CollectionCancellationTokenSource;
#endregion

#region Asset
        // Manages assets, including loading and selecting assets.
        // Handles asset-related events and actions.
        public static Action<bool, string> RequestAssets;
        public static Action<ProjectDescriptor, Action<bool>> CheckHaveWriteAccess;
        public static Action<AssetCreationParameters> AssetCreation;
        public static event Action<AssetCreationParameters, IAsset, float?, string, CancellationTokenSource> AssetCreationProgress;
        public static event Action<AssetInfo> NewVersionAvailable;
        public static Action<SortingType, string> UpdateSortingType;
        public static Action<bool> PauseResumeVersionChecking;
        
        public static Action<AssetInfo, Action<List<(string, string, bool)>>> GetLinkedProjects;
        
        private static AssetInfo? _selectedAsset, _selectedParentAsset, _newerVersionAsset;
        public static AssetInfo? SelectedAsset => _selectedAsset;
        public static AssetInfo? SelectedParentAsset => _selectedParentAsset;
        public static AssetInfo? NewerVersionAsset => _newerVersionAsset;
        
        public static event Action<List<AssetInfo>> AssetsLoaded;
        public static event Action<IAssetProject, CollectionDescriptor?> AllAssetsLoaded;
        public static Action<AssetInfo> AssetSelected;
        public static Action<AssetInfo?> ParentAssetSelected;
        public static Action AssetDeselected;
        public static Action<string> AssetSearch;
        public static Action<IAsset, Action<List<AssetInfo>>> AssetVersionRequest;
        private CancellationTokenSource m_AssetRepositoryCancellationTokenSource;
        private CancellationTokenSource m_VersionQueryTokenSource;

        private const float m_VersionCheckInterval = 10f;
        private Coroutine m_VersionCheckCoroutine;
        private static CancellationTokenSource m_VersionCheckerTokenSource;
        private static bool m_IsCheckingForNewVersionEnabled = true;
        public static bool IsCheckingForNewVersionEnabled
        {
            get => m_IsCheckingForNewVersionEnabled;
            set
            {
                m_IsCheckingForNewVersionEnabled = value;
                if (!value)
                {
                    TaskUtils.CancelTokenSource(ref m_VersionCheckerTokenSource);
                }
            }
        }

        private SortingType m_SortingType;
#endregion

#region Dataset
        // Manages datasets, including loading and selecting datasets.
        // Handles dataset-related events and actions.
        private CancellationTokenSource m_DatasetTokenSource;
        public static Action<IAsset, bool, Action<TransformationProperties?, string, CancellationTokenSource>> Trigger3DDSTransformation;
#endregion
        
        IOrganizationRepository m_OrganizationRepository => PlatformServices.OrganizationRepository;
        
        IAssetRepository m_AssetRepository => PlatformServices.ActiveAssetRepository;
        
#region Service Account
        // Manages Unity Cloud service account organization.
        // Handles service account organization-related events and actions.
        public ServiceAccountOrganization ServiceAccountOrganization { get; private set; }
#endregion

        private bool m_Initialized;

        #region Unity Messages
        
        private void Awake()
        {
            NetworkDetector.OnNetworkStatusChanged += OnNetworkStatusChanged;
        }
        
        // Initializes the controller and subscribes to events.
        private void Start()
        {
            IdentityController.AuthenticationStateChangedEvent += OnAuthStateChanged;
        }

        // Unsubscribes from events when the controller is destroyed.
        private void OnDestroy()
        {
            NetworkDetector.OnNetworkStatusChanged -= OnNetworkStatusChanged;
            IdentityController.AuthenticationStateChangedEvent -= OnAuthStateChanged;
            UnregisterActions();
        }

        #endregion

        private void UnregisterActions()
        {
            SharedUIManager.OrganizationSelected -= OnOrganizationSelected;
            SharedUIManager.AssetProjectSelected -= OnAssetProjectSelected;
            SharedUIManager.AssetCollectionSelected -= OnCollectionSelected;
            RequestOrganizations -= OnRequestOrganizations;
            RequestAssetProjects -= OnRequestAssetProjects;
            PauseResumeVersionChecking -= OnPauseResumeVersionChecking;
            RequestAssets -= OnRequestAssets;
            
            GetAssetCollectionsForProject -= OnGetAssetCollectionsForProject;
            
            AssetCreation -= OnAssetCreation;
            AssetSelected -= OnAssetSelected;
            AssetDeselected -= OnAssetDeselected;
            UpdateSortingType -= OnUpdateSortingType;
            AssetSearch -= OnAssetSearch;
            
            AssetVersionRequest -= OnAssetVersionRequest;
            ParentAssetSelected -= OnParentVersionSelected;
            
            CheckHaveWriteAccess -= OnCheckAssetProjectHasWriteAccess;
            Trigger3DDSTransformation -= Trigger3DdsTransformation;
            
            GetLinkedProjects -= OnGetLinkedProjects;
        }
        
        private void OnNetworkStatusChanged(bool connected)
        {
            if (!connected)
            {
                if (m_Initialized)
                {
                    m_Initialized = false;
                    UnregisterActions();
                }
                
                TaskUtils.CancelTokenSource(ref m_CollectionCancellationTokenSource);
                TaskUtils.CancelTokenSource(ref m_OrganizationCancellationTokenSource);
                TaskUtils.CancelTokenSource(ref m_AssetRepositoryCancellationTokenSource);
                TaskUtils.CancelTokenSource(ref m_VersionQueryTokenSource);
                TaskUtils.CancelTokenSource(ref m_VersionCheckerTokenSource);
                TaskUtils.CancelTokenSource(ref m_DatasetTokenSource);
                return;
            }

            if (!m_Initialized)
            {
                m_Initialized = true;
                SharedUIManager.OrganizationSelected += OnOrganizationSelected;
                SharedUIManager.AssetProjectSelected += OnAssetProjectSelected;
                SharedUIManager.AssetCollectionSelected += OnCollectionSelected;
                RequestOrganizations += OnRequestOrganizations;
                RequestAssetProjects += OnRequestAssetProjects;
                RequestAssets += OnRequestAssets;
                PauseResumeVersionChecking += OnPauseResumeVersionChecking;
                
                GetAssetCollectionsForProject += OnGetAssetCollectionsForProject;
            
                AssetCreation += OnAssetCreation;
                AssetSelected += OnAssetSelected;
                AssetDeselected += OnAssetDeselected;
                UpdateSortingType += OnUpdateSortingType;
                AssetSearch += OnAssetSearch;
            
                AssetVersionRequest += OnAssetVersionRequest;
                ParentAssetSelected += OnParentVersionSelected;
            
                CheckHaveWriteAccess += OnCheckAssetProjectHasWriteAccess;
                Trigger3DDSTransformation += Trigger3DdsTransformation;
            
                GetLinkedProjects += OnGetLinkedProjects;
            }

            m_SortingType = SortingType.Name;
            if (_selectedAsset.HasValue)
            {
                CancelVersionChecking();

                m_VersionCheckCoroutine = StartCoroutine(StartVersionChecking());
            }
            
            if (m_AuthenticationState == AuthenticationState.LoggedIn)
            {
                if (m_AllOrganizations == null)
                {
                    RequestOrganizations?.Invoke((result) => OrganizationsLoaded?.Invoke(result));
                }
                else
                {
                    OrganizationsLoaded?.Invoke(m_AllOrganizations);
                }
            }
        }

        private void OnPauseResumeVersionChecking(bool pause)
        {
            if (pause)
            {
                CancelVersionChecking();
            }
            else
            {
                CancelVersionChecking();
                m_VersionCheckCoroutine = StartCoroutine(StartVersionChecking());
            }
        }

        private void CancelVersionChecking()
        {
            if (m_VersionCheckCoroutine != null)
            {
                TaskUtils.CancelTokenSource(ref m_VersionCheckerTokenSource);
                StopCoroutine(m_VersionCheckCoroutine);
            }
        }


        private void OnAuthStateChanged(AuthenticationState state)
        {
            m_AuthenticationState = state;
            if (state == AuthenticationState.LoggedIn)
            {
                _ = GetOrganizations((result) => OrganizationsLoaded?.Invoke(result));
            } else if (state is AuthenticationState.AwaitingLogout or AuthenticationState.LoggedOut)
            {
                if (PlatformServices.ServiceAccountCredentials != null)
                {
                    ServiceAccountOrganization = new ServiceAccountOrganization(PlatformServices.ServiceAccountCredentials.OrganizationId,
                        PlatformServices.ServiceAccountCredentials.OrganizationName);
                }
                
                m_AllOrganizations?.Clear();
                m_AllAssetProjects?.Clear();
                SelectedOrganization = null;
                SelectedAssetProject = null;
                SelectedCollection = null;
                _selectedAsset = null;
                AssetDeselected?.Invoke();
                
                TaskUtils.CancelTokenSource(ref m_AssetRepositoryCancellationTokenSource);
                TaskUtils.CancelTokenSource(ref m_VersionQueryTokenSource);
                TaskUtils.CancelTokenSource(ref m_VersionCheckerTokenSource);
                TaskUtils.CancelTokenSource(ref m_DatasetTokenSource);
                TaskUtils.CancelTokenSource(ref m_OrganizationCancellationTokenSource);
                TaskUtils.CancelTokenSource(ref m_CollectionCancellationTokenSource);
            }
        }
    }
}
