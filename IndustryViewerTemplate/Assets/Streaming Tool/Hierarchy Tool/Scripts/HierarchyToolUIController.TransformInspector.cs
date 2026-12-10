using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RuntimeGizmos;
using UnityEngine;
using UnityEngine.UIElements;
using Unity.Cloud.Common;
using Unity.Cloud.DataStreaming.Runtime;
using Unity.AppUI.UI;
using Unity.Cloud.DataStreaming.Metadata;
using Unity.Mathematics;
using Unity.Cloud.HighPrecision.Runtime;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using Unity.Industry.Viewer.Assets;
using Vector3Field = Unity.AppUI.UI.Vector3Field;
using Button = Unity.AppUI.UI.Button;
using System.Collections;
using Unity.Industry.Viewer.Shared;
#if ENABLE_MULTIPLAY
using Unity.Collections;
#endif

namespace Unity.Industry.Viewer.Streaming.Hierarchy
{
    public partial class HierarchyToolUIController
    {
        private void OnGizmoRotationModeButtonClicked()
        {
            m_PositionModeButton.primary = false;
            m_RotationModeButton.primary = true;
            m_HierarchyController.SwitchGizmoMode(TransformType.Rotate);
        }

        private void OnGizmoPositionModeButtonClicked()
        {
            m_PositionModeButton.primary = true;
            m_RotationModeButton.primary = false;
            m_HierarchyController.SwitchGizmoMode(TransformType.Move);
        }

        private void OnSnapValueChanged(ChangeEvent<float> evt)
        {
            float value = Mathf.Round(evt.newValue * 10) / 10;
            m_GridViewManager?.SetGridUnit(value);
            TransformGizmo.Instance.movementSnap = value;
            TransformGizmo.Instance.rotationSnap = value;
        }

        private void OnSnapValueChanging(ChangingEvent<float> evt)
        {
            float value = Mathf.Round(evt.newValue * 10) / 10;
            m_GridViewManager?.SetGridUnit(value);
            TransformGizmo.Instance.movementSnap = value;
            TransformGizmo.Instance.rotationSnap = value;
        }

        private void OnResetPositionButtonClicked()
        {
            Transform selectedTransform = (m_TransformInspectorElement.userData as StreamingModel).transform;
            if (selectedTransform == null) return;
            selectedTransform.localPosition = Vector3.zero;
            selectedTransform.localRotation = Quaternion.identity;
            m_PositionField.SetValueWithoutNotify(Vector3.zero);
            m_RotationField.SetValueWithoutNotify(Vector3.zero);
        }

        private void OnResetAllVisibilityButtonClicked()
        {
            HierarchyToolController.ResetVisibility(false);
        }

        private void OnRotationFieldValueChanging(ChangingEvent<Vector3> evt)
        {
            Transform selectedTransform = (m_TransformInspectorElement.userData as StreamingModel).transform;
            if (selectedTransform == null) return;
            selectedTransform.localRotation = Quaternion.Euler(evt.newValue);
        }

        private void OnRotationFieldValueChanged(ChangeEvent<Vector3> evt)
        {
            Transform selectedTransform = (m_TransformInspectorElement.userData as StreamingModel).transform;
            if (selectedTransform == null) return;
            selectedTransform.localRotation = Quaternion.Euler(evt.newValue);
        }

        private void OnPositionFieldValueChanging(ChangingEvent<Vector3> evt)
        {
            Transform selectedTransform = (m_TransformInspectorElement.userData as StreamingModel).transform;
            if (selectedTransform == null) return;
            selectedTransform.localPosition = evt.newValue;
            m_HierarchyController.UpdateTransformHandlePosition();
        }

        private void OnPositionFieldValueChanged(ChangeEvent<Vector3> evt)
        {
            Transform selectedTransform =  (m_TransformInspectorElement.userData as StreamingModel).transform;
            if (selectedTransform == null) return;
            selectedTransform.localPosition = evt.newValue;
            m_HierarchyController.UpdateTransformHandlePosition();
        }

        private void EnableTransformInspector(bool enable, StreamingModel streamingModel)
        {
            if (streamingModel == null)
            {
#if ENABLE_MULTIPLAY
                UnlockModel();
#endif
                if (m_HierarchyController != null)
                {
                    m_HierarchyController.HierarchyToolSceneListener.ResetHighlight();
                    //m_HierarchyController.HighlightModifier?.Reset();
                    m_HierarchyController.DestroyTransformHandle();
                }

                if (m_TransformInspectorElement != null)
                {
                    m_TransformInspectorElement.userData = null;
                    m_TransformInspectorElement.SetEnabled(false);
                }
                return;
            }
            m_TransformInspectorElement?.SetEnabled(enable);
            if (enable)
            {
                if(m_TransformInspectorElement == null) return;
                m_PositionField?.SetValueWithoutNotify(streamingModel.transform.localPosition);
                m_RotationField?.SetValueWithoutNotify(streamingModel.transform.localEulerAngles);
                m_TransformInspectorElement.userData = streamingModel;
                m_PositionModeButton.primary = true;
                m_RotationModeButton.primary = false;
                m_HierarchyController?.CreateTransformHandle(streamingModel.transform, TransformType.Move);
                //RuntimeTransformHandle.Instance.snap = m_SnapValueField.value;
#if ENABLE_MULTIPLAY
                HierarchyToolController.LockModel?.Invoke(streamingModel.transform.name, true);
#endif
            }
            else
            {
#if ENABLE_MULTIPLAY
                UnlockModel();
#endif
                m_HierarchyController?.DestroyTransformHandle();
                m_PositionField?.SetValueWithoutNotify(Vector3.zero);
                m_RotationField?.SetValueWithoutNotify(Vector3.zero);
                if (m_TransformInspectorElement != null)
                {
                    m_TransformInspectorElement.userData = null;
                }
            }
        }
        
#if ENABLE_MULTIPLAY
        private void UnlockModel()
        {
            if (m_TransformInspectorElement.userData != null)
            {
                var selected = (m_TransformInspectorElement.userData as StreamingModel);
                if (selected != null)
                {
                    HierarchyToolController.LockModel?.Invoke(selected.transform.name, false);
                }
            }
        }
#endif

        public void ClearTransformInspector()
        {
            EnableTransformInspector(false, null);
            m_HierarchyTreeView.ClearSelection();
            m_HierarchyController.DestroyTransformHandle();
        }
    }
}
