using System;
using Unity.Industry.Viewer.Shared;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Industry.Viewer.Streaming;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.AR.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.XR.ARSubsystems;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Industry.Viewer.Assets;
using Unity.Cloud.Assets;
using Unity.Cloud.HighPrecision.Runtime;
using Unity.Cloud.DataStreaming.Runtime;
using Unity.Mathematics;

#if UNITY_IOS && !UNITY_EDITOR
using AssetInfo = Unity.Industry.Viewer.Assets.AssetInfo;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine.XR.ARKit;
using Unity.Collections;
#endif

namespace Unity.Industry.Viewer.Navigation.MobileAR
{
    
    public enum ARState
    {
        Placing,
        Positioning,
        ConfirmPosition
    }
    
    //[DefaultExecutionOrder(-100)]
    public partial class MobileARController : ARPlacementNavigationOption
    {
        private class SimpleTransformValues
        {
            public float PositionX;
            public float PositionY;
            public float PositionZ;
            public float RotationX;
            public float RotationY;
            public float RotationZ;
            public float RotationW;
            public float Scale;
            public string TrackableID;
            
            public SimpleTransformValues()
            {
            }
            
            public SimpleTransformValues(ARAnchor arAnchor, Transform parent, string trackableID)
            {
                var localPosition = parent.InverseTransformPoint(arAnchor.transform.position);
                var localRotation = arAnchor.transform.localRotation;
                
                PositionX = localPosition.x;
                PositionY = localPosition.y;
                PositionZ = localPosition.z;
                RotationX = localRotation.x;
                RotationY = localRotation.y;
                RotationZ = localRotation.z;
                RotationW = localRotation.w;
                Scale = arAnchor.transform.localScale.x;
                TrackableID = trackableID;
            }
        }
        
        public static Action<ARState> ARStateChange;
        public static Action<bool> RequestOcclusionOnOff;
        public static event Action TwoFingerDragging;
        public static event Action PinchScaling;
        public static event Action FoundMapping;
        
#region AR Anchor
        public static event Action<bool> WorldMapSaveReady;
        public static event Action<bool, string> WorldAnchorFileSave;
        public static event Action<bool> WorldAnchorFileLoad;
        public static event Action WorldAnchorAligned;
        public static event Action<string> LoadMapError;
#endregion
        
        [FormerlySerializedAs("ARSessionGO")]
        [Header("AR Components")]
        [SerializeField] private ARSession ARSession;

        [SerializeField] private GameObject XROriginGO;
        
        [SerializeField]
        private ARPlaneManager m_ARPlaneManager;
        
        [SerializeField]
        private LayerMask m_ARPlaneLayerMask;
        
        [SerializeField]
        AROcclusionManager m_AROcclusionManager;
        
        [SerializeField]
        private ARRaycastManager m_ARRaycastManager;
        
        [SerializeField]
        private ARMeshManager m_ARMeshManager;

        [SerializeField] private GameObject m_placingMakerPrefab;
        private GameObject m_placingMakerGO;
        
        private List<ARRaycastHit> m_RaycastHit;
        private ARPlane m_SelectedPlane;
        
        private bool m_Initialized = false;
        private bool m_IsSupported = false;
        public bool HasWriteAccess { get; private set; }
        public bool OcclusionManagerIsOn => m_AROcclusionManager.currentEnvironmentDepthMode != EnvironmentDepthMode.Disabled;
        
        [Header("Input")]
        [SerializeField]
        XRRayInteractor m_ARInteractor;
        
        public ARState CurrentARState => m_ARState;
        public override bool IsPositionConfirmed => m_ARState == ARState.ConfirmPosition;
        
        private ARState m_ARState = ARState.Positioning;

        [SerializeField] private XRInputValueReader<Vector2> m_TwoFingerDragDelta;
        
        [SerializeField] private XRInputValueReader<float> m_PinchDelta;
        
        private CameraUtility m_Utility;
        
        private WaitForEndOfFrame m_WaitForEndOfFrame = new WaitForEndOfFrame();
        
        private Coroutine m_DragCoroutine;
        
        private DoubleBounds? m_CurrentBounds;
        
        public bool MeshManagerSupported => m_ARMeshManager != null && m_ARMeshManager.subsystem != null;

#region AR Anchor

        private const string k_WorldMapFileFormat = ".worldmap";
        private const string k_DataSetName = "ARAnchorMap";
        private const string k_MetaDataKey = "Spatial_Anchors";
        CancellationTokenSource dataSetTokenSource;
        private IDataset m_ARAnchorMapDataSet;
        IFile m_WorldMapFile;
        SimpleTransformValues m_TargetTransformValues;
        private bool m_IsSavingMap;
        public bool isWorldMapFound { get; private set; } = false;
        public Transform TargetTrackable {get; private set;}
        IAssetRepository m_AssetRepository => PlatformServices.AssetRepository;
        
        string localWorldMapFilePath => Path.Combine(Application.persistentDataPath, StreamingModelController.StreamingAsset.Value.Asset.Descriptor.AssetId + k_WorldMapFileFormat);
        
        public bool IsWorldMapSupported
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return ARSession.subsystem is ARKitSessionSubsystem && ARKitSessionSubsystem.worldMapSupported;
#elif UNITY_EDITOR
                return true;
#endif
                return false;
            }
        }

#endregion


        public override void Initialize()
        {
            m_Utility = new CameraUtility(navigationCamera);
            GameObject arChecker = new GameObject("AR Checker");
            CoroutineRunner coroutineRunner = arChecker.AddComponent<CoroutineRunner>();
            coroutineRunner.RunCoroutine(CheckARSupport(), () =>
            {
                m_Initialized = true;
            });
            navigationOptionUIComponent ??= GetComponent<NavigationOptionUI>();
            ARStateChange += SwitchToState;
            RequestOcclusionOnOff += OnRequestOcclusionOnOff;
            StreamingModelController.BoundsUpdated += OnBoundsUpdated;
        }

        public override void Uninitialize()
        {
            StreamingModelController.BoundsUpdated -= OnBoundsUpdated;
        }

        private void OnEnable()
        {
            TransformController.Instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            TransformController.Instance.transform.localScale = Vector3.one;
            StreamToolsController.DisableAllTools?.Invoke(true);
            ToolPanelUIController.CloseToolPanel?.Invoke();
            //  instantiate the placeholder and hide it
            m_placingMakerGO = Instantiate(m_placingMakerPrefab, Vector3.zero, Quaternion.identity);
            m_placingMakerGO.transform.localScale = Vector3.one;
            m_placingMakerGO.SetActive(false);
        }

        private void Start()
        {
            m_TwoFingerDragDelta.inputActionReference.action.performed += OnDragDeltaPerformed;
            m_TwoFingerDragDelta.inputActionReference.action.canceled += OnDragDeltaCancelled;
            m_PinchDelta.inputActionReference.action.performed += OnPinchDeltaPerformed;
            m_PinchDelta.inputActionReference.action.canceled += OnPinchDeltaCancelled;
        }

        private void Update()
        {
            if (m_CurrentBounds is not null)
            {
                var newBounds = StreamingUtils.ReturnBounds(m_CurrentBounds.Value);
                m_Utility.SetClipPlane(newBounds);
                Camera.main.nearClipPlane = 0.01f;
            }
            
            if (m_ARState == ARState.Placing)
            {
                if (TransformController.Instance == null) return;

                m_RaycastHit ??= new List<ARRaycastHit>();
                var ray = new Ray(navigationCamera.transform.position, navigationCamera.transform.forward);
                if (m_ARRaycastManager.Raycast(ray, m_RaycastHit, TrackableType.PlaneWithinBounds))
                {
                    if (m_RaycastHit.Count == 0)
                    {
                        DisableMarker();
                        return;
                    }
                    
                    //  display the placeholder duting ARState.Placing instead of the model itself
                    m_placingMakerGO.SetActive(true);
                    m_placingMakerGO.transform.position = m_RaycastHit[0].pose.position;
                    m_SelectedPlane = m_RaycastHit[0].trackable as ARPlane;
                }
                else
                {
                    DisableMarker();
                }
            }
            WorldMapSaveReady?.Invoke(true);
#if UNITY_IOS && !UNITY_EDITOR
            var sessionSubsystem = (ARKitSessionSubsystem)ARSession.subsystem;
            if (sessionSubsystem == null)
            {
                Debug.LogError("No session subsystem available.");
                return;
            }
            if (!m_IsSavingMap)
            {
                bool isSaveMapReady = !m_IsSavingMap && sessionSubsystem.worldMappingStatus == ARWorldMappingStatus.Mapped && (m_ARState == ARState.ConfirmPosition || m_ARState == ARState.Positioning);
                WorldMapSaveReady?.Invoke(isSaveMapReady);
            }

            if (sessionSubsystem.worldMappingStatus == ARWorldMappingStatus.Mapped && m_TargetTransformValues != null
                && TargetTrackable == null)
            {
                Debug.Log("Finding mapped trackable...");
                foreach (var trackable in m_ARPlaneManager.trackables)
                {
                    if (!string.Equals(trackable.trackableId.ToString(), m_TargetTransformValues.TrackableID)) continue;
                    TargetTrackable = trackable.transform;
                }
                if (TargetTrackable == null) return;
                FoundMapping?.Invoke();
            }
#endif

            void DisableMarker()
            {
                m_PinchDelta.inputActionReference.action.Disable();
                m_placingMakerGO?.SetActive(false);
                m_SelectedPlane = null;
                TransformController.Instance.gameObject.SetActive(false);
            }
        }

        public void ConfirmMapping(bool confirm)
        {
            if (!confirm)
            {
                m_TargetTransformValues = null;
                TargetTrackable = null;
                return;
            }
            TransformController.Instance.gameObject.SetActive(true);
            var targetPosition = TargetTrackable.TransformPoint(new Vector3(m_TargetTransformValues.PositionX, m_TargetTransformValues.PositionY, m_TargetTransformValues.PositionZ));
            Quaternion resultRotation = new Quaternion(m_TargetTransformValues.RotationX, m_TargetTransformValues.RotationY, m_TargetTransformValues.RotationZ, m_TargetTransformValues.RotationW);
            TransformController.Instance.transform.position = targetPosition;
            TransformController.Instance.transform.localRotation = resultRotation;
            TransformController.Instance.transform.localScale = Vector3.one * m_TargetTransformValues.Scale;
            m_placingMakerGO.SetActive(false);
            m_TargetTransformValues = null;
            TargetTrackable = null;
            WorldAnchorAligned?.Invoke();
            ARStateChange?.Invoke(ARState.ConfirmPosition);
        }

        private void OnTapAction(Vector3 obj)
        {
            if(m_TargetTransformValues != null) return;
            StartCoroutine(WaitForEndOfFrameTouch());
            return;
            
            IEnumerator WaitForEndOfFrameTouch()
            {
                yield return m_WaitForEndOfFrame;
                var isPointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1);
                if (!isPointerOverUI)
                {
                    if (!m_placingMakerGO.activeSelf || m_SelectedPlane == null) yield break;

                    if (!TransformController.Instance.gameObject.activeSelf)
                    {
                        m_OriginalPosition = m_placingMakerGO.transform.position;
                        TransformController.Instance.transform.position = m_OriginalPosition;
                        
                        //Make sure object is facing the camera
                        Vector3 directionToCamera = (navigationCamera.transform.position - m_OriginalPosition).normalized;
                        directionToCamera.y = 0; // Keep the rotation on the horizontal plane
                        m_OriginalRotation = Quaternion.LookRotation(-directionToCamera);
                        
                        TransformController.Instance.transform.rotation = m_OriginalRotation;
                        
                        TransformController.Instance.gameObject.SetActive(true);
                        m_placingMakerGO.SetActive(false);

                        //  get bound and AR plane size to compute better scale factor
                        StreamingModelController streamingModelController = FindAnyObjectByType<StreamingModelController>(FindObjectsInactive.Include);
                        DoubleBounds tmpBounds = streamingModelController.GetWorldBounds();
                        double width = tmpBounds.Max.x - tmpBounds.Min.x;
                        double depth = tmpBounds.Max.z - tmpBounds.Min.z;
                        float planeWidth = m_SelectedPlane.size.x;
                        float planeDepth = m_SelectedPlane.size.y;

                        // Calculate the scale ratio for both width and depth
                        float widthRatio = planeWidth / (float)width;
                        float depthRatio = planeDepth / (float)depth;

                        // Choose the smaller of the two ratios to ensure the model fits entirely
                        float scaleFactor = Mathf.Min(widthRatio, depthRatio);
                        scaleFactor = Mathf.Min(scaleFactor, 1f); // Optional: Limit the maximum scale factor to avoid excessively large models
                        Debug.Log($"Calculated scale factor: {scaleFactor}");

                        //  set the initial scale factor
                        Scale(scaleFactor);
                    }
                    ARStateChange?.Invoke(ARState.Positioning);
                }
            }
        }


        private void OnDisable()
        {
            dataSetTokenSource?.Cancel();
            dataSetTokenSource?.Dispose();
            dataSetTokenSource = null;
            InteractionController.UnsubscribeTap(this);
            var transformControllerInstance = TransformController.Instance;
            if (transformControllerInstance != null)
            {
                transformControllerInstance.gameObject.SetActive(true);
                transformControllerInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                transformControllerInstance.transform.localScale = Vector3.one;
            }
            
            m_TwoFingerDragDelta.inputActionReference.action.Disable();
            m_PinchDelta.inputActionReference.action.Disable();
            m_placingMakerGO.SetActive(false);
            
            foreach (var plane in m_ARPlaneManager.trackables)
            {
                plane.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            ARStateChange -= SwitchToState;
            RequestOcclusionOnOff -= OnRequestOcclusionOnOff;
            m_TwoFingerDragDelta.inputActionReference.action.performed -= OnDragDeltaPerformed;
            m_TwoFingerDragDelta.inputActionReference.action.canceled -= OnDragDeltaCancelled;
            m_PinchDelta.inputActionReference.action.performed -= OnPinchDeltaPerformed;
            m_PinchDelta.inputActionReference.action.canceled -= OnPinchDeltaCancelled;
        }
        
        private void OnBoundsUpdated(DoubleBounds arg1, bool arg2)
        {
            m_CurrentBounds = arg1;
        }

        private void OnRequestOcclusionOnOff(bool newState)
        {
            m_AROcclusionManager.requestedEnvironmentDepthMode = newState ? EnvironmentDepthMode.Medium : EnvironmentDepthMode.Disabled;
            m_ARMeshManager.enabled = newState;
            foreach (var mesh in m_ARMeshManager.meshes)
            {
                mesh.gameObject.SetActive(newState);
            }
            //Debug.Log($"Occlusion {newState}, Mode {m_AROcclusionManager.requestedEnvironmentDepthMode}, Mesh {m_ARMeshManager.enabled}");
        }

        private void Move(Vector3 dir)
        {
            TransformController.Instance.transform.position += dir;
        }


        private void SwitchToState(ARState newState)
        {
            m_ARState = newState;
            Debug.Log("ARState: " + m_ARState);
            if (newState == ARState.ConfirmPosition) RaisePositionConfirmed();
            switch (m_ARState)
            {
                case ARState.Placing:
                    m_ARPlaneManager.enabled = true;
                    foreach (var trackable in m_ARPlaneManager.trackables)
                    {
                        trackable.gameObject.SetActive(true);
                    }
                    m_TwoFingerDragDelta.inputActionReference.action.Disable();
                    m_PinchDelta.inputActionReference.action.Disable();
                    TransformController.Instance.transform.localScale = Vector3.one;
                    TransformController.Instance.gameObject.SetActive(false);
                    InteractionController.SubscribeTap(this, OnTapAction);
                    break;
                
                case ARState.Positioning:
                    m_ARPlaneManager.enabled = true;
                    foreach (var trackable in m_ARPlaneManager.trackables)
                    {
                        trackable.gameObject.SetActive(true);
                    }
                    InteractionController.UnsubscribeTap(this);
                    m_TwoFingerDragDelta.inputActionReference.action.Enable();
                    m_PinchDelta.inputActionReference.action.Enable();
                    break;
                
                case ARState.ConfirmPosition:
                    foreach (var trackable in m_ARPlaneManager.trackables)
                    {
                        trackable.gameObject.SetActive(false);
                    }
                    m_ARPlaneManager.enabled = false;
                    m_TwoFingerDragDelta.inputActionReference.action.Disable();
                    m_PinchDelta.inputActionReference.action.Disable();
                    break;
            }
        }
        
        
        public override void OnNavigationOptionEnable()
        {
            XROriginGO.SetActive(true);
            ARSession.gameObject.SetActive(true);
            HasWriteAccess = false;
            isWorldMapFound = false;
            if (!NetworkDetector.RequestedOfflineMode)
            {
                AssetsController.CheckHaveWriteAccess?.Invoke(StreamingModelController.StreamingAsset.Value.Asset.Descriptor.ProjectDescriptor, (hasPermission) =>
                {
                    HasWriteAccess = hasPermission;
                });
            }
            TransformController.Instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            TransformController.Instance.transform.localScale = Vector3.one;
            StreamingModelController.AddObserver?.Invoke(navigationCamera);
            ARStateChange?.Invoke(ARState.Placing);
            m_AROcclusionManager.requestedEnvironmentDepthMode = EnvironmentDepthMode.Disabled;
            m_ARMeshManager.enabled = false;
            if(m_ARMeshManager.meshes != null){
                foreach (var mesh in m_ARMeshManager.meshes)
                {
                    mesh.gameObject.SetActive(false);
                }
            }
            
            if(!IsWorldMapSupported) return;
            _ = CheckIfWorldMapExists();
            return;
        }
        

        public override void OnNavigationOptionDisable()
        {
            ARSession.gameObject.SetActive(false);
            XROriginGO.SetActive(false);
            TransformController.Instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            m_TwoFingerDragDelta.inputActionReference.action.Disable();
            m_PinchDelta.inputActionReference.action.Disable();
            TransformController.Instance.transform.localScale = Vector3.one;
            
            // Deactivate ARPlane objects
            foreach (var plane in m_ARPlaneManager.trackables)
            {
                plane.gameObject.SetActive(false);
            }
        }

        private IEnumerator CheckARSupport()
        {
            if(m_Initialized) yield break;
            m_Initialized = true;

#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            yield return new WaitForEndOfFrame();
            if (!XRGeneralSettings.Instance.Manager.isInitializationComplete)
            {
                yield return XRGeneralSettings.Instance.Manager.InitializeLoader();
                if (XRGeneralSettings.Instance.Manager.activeLoader == null)
                {
                    yield break;
                }
                XRGeneralSettings.Instance.Manager.StartSubsystems();
            }
            
            if(ARSession.state == ARSessionState.None || ARSession.state == ARSessionState.CheckingAvailability)
            {
                yield return ARSession.CheckAvailability();
            }

            switch (ARSession.state)
            {
                case ARSessionState.Unsupported:
                    yield break;
                case ARSessionState.NeedsInstall:
                    yield return ARSession.Install();
                    break;
            }

            if(ARSession.state == ARSessionState.Ready)
            {
                m_IsSupported = true;
            }

            yield break;
#endif

#if UNITY_EDITOR
            m_IsSupported = true;
            yield break;
#endif
            
            m_IsSupported = false;
        }

        public override bool IsSupported()
        {
#if UNITY_EDITOR
            return true;
#else
            return m_Initialized && m_IsSupported;
#endif
        }


    }
}
