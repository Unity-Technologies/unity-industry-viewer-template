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
    public class StreamingUILayoutController : IDisposable
    {
        private AssetInfo? m_Asset;
        private Action<AssetInfo> m_DownloadAssetAction;
        private Action<AssetInfo> m_StreamAssetAction;
        
        private IconButton m_DownloadStreamingAssetButton;
        private ActionButton m_StreamButton;
        
        public StreamingUILayoutController(AssetInfo asset,
            IconButton downloadStreamingAssetButton,
            ActionButton streamButton,
            Action<AssetInfo> downloadAssetAction, Action<AssetInfo> streamAssetAction)
        {
            m_Asset = asset;
            m_DownloadStreamingAssetButton = downloadStreamingAssetButton;
            m_StreamButton = streamButton;
            m_DownloadAssetAction = downloadAssetAction;
            m_StreamAssetAction = streamAssetAction;
        }

        public void OnDownloadAsset()
        {
            if(!m_DownloadStreamingAssetButton.enabledSelf) return;
            m_DownloadStreamingAssetButton.SetEnabled(false);
            
            if (SharedUIManager.SelectedAsset.HasValue &&
                StreamAssetUIController.IsSameAssetButDifferentVersion(SharedUIManager.SelectedAsset.Value, m_Asset.Value))
            {
                m_DownloadAssetAction?.Invoke(SharedUIManager.SelectedAsset.Value);
            }
            else
            {
                m_DownloadAssetAction?.Invoke(m_Asset.Value);
            }
        }
        
        public void DirectStreamAsset()
        {
            if(!m_StreamButton.enabledSelf) return;
            m_StreamButton.SetEnabled(false);
            m_StreamAssetAction?.Invoke(m_Asset.Value);
        }

        public void Dispose()
        {
            m_Asset = null;
            m_DownloadAssetAction = null;
            m_StreamAssetAction = null;
        }
    }
    
    public partial class StreamAssetUIController : MonoBehaviour
    {
        public static Action<AssetInfo> DownloadCacheFinished;

        /// <summary>
        /// External implementation of DeepLink creation logic for reducing coupling.
        /// </summary>
        public static event Action<VisualElement> DeepLinkCreationHandler;

        [SerializeField]
        StyleSheet m_StreamingAssetBarStyle, m_assetItemStyle;
        
        [SerializeField]
        private LocalizedString m_StreamingDataNotAvailableLocalizedString;
        
        public const string k_AssetInfoPanelRootName = "AssetInfoContainer";
        private const string k_AssetInfoPanelName = "AssetInfoPanelRoot";
        private const string k_StreamAssetButtonName = "StreamAssetButton";
        private const string k_OffloadAssetButtonName = "OffloadAssetButton";
        public const string k_CopyDeepLinkButtonName = "CopyDeepLinkButton";
        private const string k_AssetInfoPanelTopName = "AssetInfoPanelTop";
        private const string k_DownloadStreamingAssetButtonName = "DownloadStreamingAssetButton";
        private const string k_DirectDownload3DDSButtonName = "DirectDownload3DDSButton";
        private const string k_3DDSButtonName = "3DDSButton";
        private const string k_VerBoxName = "VerBox";

        [SerializeField]
        private VisualTreeAsset m_AssetItem3DDSUITemplate;
        
        [SerializeField]
        private VisualTreeAsset m_StreamingAssetBarTemplate;
        
        [SerializeField]
        private VisualTreeAsset m_DirectStreamAssetModalTemplate;

        private VisualElement m_AssetBar;
        private VisualElement m_AssetInfoPanelRoot;
        private VisualElement m_AssetInfoPanel;
        private VisualElement m_AssetInfoPanelTop;
        private ActionButton m_StreamButton;
        private ActionButton m_CopyDeepLinkButton;
        private ActionButton m_OffloadAssetButton;
        private ProgressActionButton m_DownloadStreamingAssetButton;
        private CircularProgress m_DownloadProgress;
        
        private Dictionary<IAsset, DownloadStreamingDataController> m_DownloadStreamingDataControllers;
        
        private IDataset m_StreamingDataset, m_SourceDataSet;
        
        bool hasInitiated = false;
        private IAsset m_currentOpenedAsset;

        private Modal m_DirectStreamAssetModal;

        private Modal m_TopActionModal;

        private AssetsInfoUIToolkitController AssetsInfoUIToolkitController
        {
            get
            {
                if (m_AssetsInfoUIToolkitController != null) return m_AssetsInfoUIToolkitController;
                var assetsInfoUIToolkitController = FindFirstObjectByType<AssetsUIToolkitController>();
                if (assetsInfoUIToolkitController != null)
                {
                    m_AssetsInfoUIToolkitController = assetsInfoUIToolkitController.AssetInfoUIController as AssetsInfoUIToolkitController;
                }
                return m_AssetsInfoUIToolkitController;
            }
            
            set => m_AssetsInfoUIToolkitController = value;
        }

        private AssetsInfoUIToolkitController m_AssetsInfoUIToolkitController;

        #region Localization

        [SerializeField]
        private LocalizedString m_RemoveAssetTitleLocalizedString;

        [SerializeField]
        private LocalizedString m_RemoveAssetDescriptionLocalizedString;

        [SerializeField]
        private LocalizedString m_RemoveLocalizedString;

        [SerializeField]
        private LocalizedString m_Toast_AssetRemovedLocalizedString;

        [SerializeField]
        private LocalizedString m_CancelLocalizedString;

        [SerializeField]
        private LocalizedString m_DownloadAssetTitleLocalizedString;

        [SerializeField]
        private LocalizedString m_DownloadAssetDescriptionLocalizedString;

        [SerializeField]
        private LocalizedString m_DownloadLocalizedString;

        [SerializeField]
        private LocalizedString m_Toast_DownloadingAssetLocalizedString;

        [SerializeField]
        private LocalizedString m_Toast_FinishDownloadLocalizedString;

        [SerializeField]
        private LocalizedString m_LoadLayoutLocalizedString;

        [SerializeField]
        private LocalizedString m_StreamLocalizedString;

        [SerializeField]
        private LocalizedString m_CloudLocalizedString;

        [SerializeField]
        private LocalizedString m_LocalLocalizedString;

        [SerializeField]
        private LocalizedString m_PickDataTitleLocalizedString;

        [SerializeField]
        private LocalizedString m_PickDataDescriptionLocalizedString;

        [SerializeField]
        private LocalizedString m_PreserveLocalizedString;

        [SerializeField]
        private LocalizedString m_RemoveLayoutAssetDescriptionLocalizedString;

        [SerializeField]
        private LocalizedString m_RemoveReferencedAssetDescriptionLocalizedString;

        [SerializeField]
        private LocalizedString m_KeepOrUpdateLocalAssetDescriptionLocalizedString;
        
        [SerializeField]
        private LocalizedString m_ReadyForLocalStreamingLocalizedString;
        
        [SerializeField]
        private LocalizedString m_UpdateLocalStreamingLocalizedString;
        
        [SerializeField]
        private LocalizedString m_UpdateLocalizedString;

        protected const string k_AssetLocalisedTable = "Shared";
        protected const string k_VersionKey = "Version Smart";

        #endregion

        private bool m_IsStreamFunctionalityActive = true;
        public bool IsStreamFunctionalityActive
        {
            get => m_IsStreamFunctionalityActive;
            set
            {
                m_IsStreamFunctionalityActive = value;

                if (value && m_StreamButton == null)
                {
                    ActivateStreamFunctionality();
                }

                if (m_StreamButton != null && !value)
                {
                    DeactivateStreamFunctionality();
                }
            }
        }

        private bool m_IsDownOffloadFunctionalityActive = true;
        public bool IsDownOffloadFunctionalityActive
        {
            get => m_IsDownOffloadFunctionalityActive;
            set
            {
                m_IsDownOffloadFunctionalityActive = value;
            }
        }

        private void Awake()
        {
            NetworkDetector.OnNetworkStatusChanged += OnNetworkStatusChanged;
        }
        
        // Start is called before the first frame update
        void Start()
        {
            SharedUIManager.Instance.AssetsUIDocument.rootVisualElement.styleSheets.Add(m_StreamingAssetBarStyle);
            SharedUIManager.Instance.AssetsUIDocument.rootVisualElement.styleSheets.Add(m_assetItemStyle);

            m_AssetInfoPanelRoot = SharedUIManager.Instance.AssetsUIDocument.rootVisualElement.Q<VisualElement>(k_AssetInfoPanelRootName);
            m_AssetInfoPanel = m_AssetInfoPanelRoot.Q<VisualElement>(k_AssetInfoPanelName);
            m_AssetInfoPanelTop = m_AssetInfoPanelRoot.Q<VisualElement>(k_AssetInfoPanelTopName);
            
            AssetsController.AssetSelected += AssetSelected;
            AssetsController.AssetDeselected += AssetDeselected;
            AssetsController.ParentAssetSelected += OnParentAssetSelected;
#if !UNITY_WEBGL || UNITY_EDITOR
            DownloadStreamingDataController.KeepExistingAssets += OnToAskToKeepExistingAssets;
            OfflineModeAssetsController.AssetSelected += AssetSelected;
            OfflineModeAssetsController.AssetDeselected += AssetDeselected;
            DownloadCacheFinished += OnDownloadCacheFinished;
#endif
        }

        private void OnDestroy()
        {
            NetworkDetector.OnNetworkStatusChanged -= OnNetworkStatusChanged;
            AssetsController.AssetSelected -= AssetSelected;
            AssetsController.AssetDeselected -= AssetDeselected;
            AssetsController.ParentAssetSelected -= OnParentAssetSelected;
            if (SharedUIManager.Instance != null && SharedUIManager.Instance.AssetGridView != null)
            {
                SharedUIManager.Instance.AssetGridView.bindItem -= GridBindItem;
                SharedUIManager.Instance.AssetGridView.unbindItem -= GridUnbindItem;
            }

            if (m_StreamButton != null)
            {
                m_StreamButton.clicked -= StreamAsset;
            }

            if (m_CopyDeepLinkButton != null)
            {
                m_CopyDeepLinkButton.clicked -= OnCopyDeepLinkButtonPress;
            }
            if (AssetsInfoUIToolkitController != null)
            {
                AssetsInfoUIToolkitController.UpdateVersionButtonAction = null;
            }
            
#if !UNITY_WEBGL || UNITY_EDITOR
            DownloadStreamingDataController.KeepExistingAssets -= OnToAskToKeepExistingAssets;
            CancelDownloads();
            
            OfflineModeAssetsController.AssetSelected -= AssetSelected;
            OfflineModeAssetsController.AssetDeselected -= AssetDeselected;
            
            DownloadCacheFinished -= OnDownloadCacheFinished;
            
            if (m_DownloadStreamingAssetButton != null)
            {
                m_DownloadStreamingAssetButton.clicked -= OnDownloadButtonPress;
            }
            
            if (m_OffloadAssetButton != null)
            {
                m_OffloadAssetButton.clicked -= OnRemoveCacheButtonPress;
            }
#endif
        }

        private void DeactivateStreamFunctionality()
        {
            m_StreamButton.DisplayOff();
            m_StreamButton.clicked -= StreamAsset;
            m_StreamButton = null;
        }

        private void ActivateStreamFunctionality()
        {
            m_StreamButton = m_AssetBar.Q<ActionButton>(k_StreamAssetButtonName);
            m_StreamButton.clicked += StreamAsset;
            m_StreamButton.DisplayOff();
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private void CancelDownloads()
        {
            if (m_DownloadStreamingDataControllers != null)
            {
                DownloadCacheFinished -= OnDownloadCacheFinished;
                foreach (var value in m_DownloadStreamingDataControllers.Values)
                {
                    value.CancelTask();
                    value.DownloadProgress -= OnDownloadProgress;
                }
                m_DownloadStreamingDataControllers.Clear();
            }
        }
#endif

        private void OnNetworkStatusChanged(bool connected)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!connected)
            {
                CancelDownloads();
            }
#endif
            if (!connected && !NetworkDetector.RequestedOfflineMode)
            {
                //If disconnected
                if (SharedUIManager.Instance.AssetGridView == null) return;
                SharedUIManager.Instance.AssetGridView.bindItem -= GridBindItem;
                SharedUIManager.Instance.AssetGridView.unbindItem -= GridUnbindItem;
                return;
            }
            //If connected
            if (SharedUIManager.Instance.AssetGridView == null) return;
#if !UNITY_WEBGL || UNITY_EDITOR
            DownloadCacheFinished -= OnDownloadCacheFinished;
            DownloadCacheFinished += OnDownloadCacheFinished;
#endif
            SharedUIManager.Instance.AssetGridView.bindItem -= GridBindItem;
            SharedUIManager.Instance.AssetGridView.unbindItem -= GridUnbindItem;
            SharedUIManager.Instance.AssetGridView.bindItem += GridBindItem;
            SharedUIManager.Instance.AssetGridView.unbindItem += GridUnbindItem;
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private async void OnToAskToKeepExistingAssets(string assetName, int requiredVersion, int localVersion, Action<bool> keepActionCallback)
        {
            var dialog = new AlertDialog()
            {
                title = await m_DownloadAssetTitleLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                description = await m_KeepOrUpdateLocalAssetDescriptionLocalizedString.GetTitleLocalizedStringForAppUIAsync(),
                variant = AlertSemantic.Confirmation
            };

            var descriptionLabel = dialog.Q<LocalizedTextElement>("appui-dialog__content");
            descriptionLabel.variables = new object[]
            {
                new Dictionary<string, object>()
                {
                    {"name", assetName},
                    {"localVersion", localVersion},
                    {"requiredVersion", requiredVersion}
                }
            };
            
            dialog.SetPrimaryAction(99, await m_PreserveLocalizedString.GetTitleLocalizedStringForAppUIAsync(), () =>
            {
                keepActionCallback?.Invoke(true);
            });
            
            dialog.SetSecondaryAction(98, await m_RemoveLocalizedString.GetTitleLocalizedStringForAppUIAsync(), () =>
            {
                keepActionCallback?.Invoke(false);
            });
            
            var modal = Modal.Build(m_AssetInfoPanelTop, dialog);
            
            modal.Show();
        }
#endif
        

    }
}
