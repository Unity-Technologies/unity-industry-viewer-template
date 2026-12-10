using UnityEngine;
using Unity.AppUI.UI;
using System.Collections;
using UnityEngine.UIElements;

namespace Unity.Industry.Viewer.Streaming.CrossSection
{
    public class SectionCutToolSceneListener : MonoBehaviour
    {
        [SerializeField] private StreamingToolAsset m_ToolAsset;
        
        IPressable m_SectionCutToolButton;
        
        private void Awake()
        {
            Shader.SetGlobalFloat(SectionCutToolController.EnableClippingShaderId, 0f);
            StreamToolSubmenuController.InitializeTools += OnInitializeTools;
        }
        
        private void OnDestroy()
        {
            StreamToolSubmenuController.InitializeTools -= OnInitializeTools;
        }

        private void OnInitializeTools(StreamingToolAsset[] obj)
        {
            StartCoroutine(WaitForUICompleted());
            return;
            
            IEnumerator WaitForUICompleted()
            {
                yield return new WaitForEndOfFrame();
                bool disableInCurrentState = false;
                // The mobile-AR controller (Streaming scene) or the VR passthrough controller
                // (Streaming VR scene), whichever is active.
                var arPlacement = FindFirstObjectByType<ARPlacementNavigationOption>(FindObjectsInactive.Exclude);
                if (arPlacement != null)
                {
                    disableInCurrentState = !arPlacement.IsPositionConfirmed;
                    if (disableInCurrentState)
                    {
                        ARPlacementNavigationOption.PositionConfirmed += OnPositionConfirmed;

                        void OnPositionConfirmed()
                        {
                            ARPlacementNavigationOption.PositionConfirmed -= OnPositionConfirmed;
                            ButtonStatus(true);
                        }
                    }
                }

                if (disableInCurrentState)
                {
                    ButtonStatus(false);
                }
            }
        }

        private void ButtonStatus(bool state)
        {
            var streamToolUIControllers =
                FindObjectsByType<StreamToolsUIControllerBase>(FindObjectsInactive.Exclude,
                    FindObjectsSortMode.None);
            foreach (var streamToolsUIControllerBase in streamToolUIControllers)
            {
                if(streamToolsUIControllerBase.ToolButtons == null) continue;
                if(streamToolsUIControllerBase.ToolButtons.TryGetValue(m_ToolAsset, out m_SectionCutToolButton))
                {
                    var toolButton = m_SectionCutToolButton as VisualElement;
                    toolButton?.SetEnabled(state);
                }
            }
        }
    }
}
