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
    public partial class MobileARController
    {
        private void OnPinchDeltaCancelled(InputAction.CallbackContext action)
        {
            m_TwoFingerDragDelta.inputActionReference.action.Enable();
        }
        
        private void OnPinchDeltaPerformed(InputAction.CallbackContext action)
        {
            if(!action.performed) return;
            StartCoroutine(WaitForEndOfFrameTouch());
            return;
            
            IEnumerator WaitForEndOfFrameTouch()
            {
                yield return m_WaitForEndOfFrame;
                var isPointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1);
                if (!isPointerOverUI)
                {
                    if (!TransformController.Instance.gameObject.activeSelf) yield break;
                    var gesture = action.ReadValue<float>();
                    var scaleThreshold = 5f;
                    if (Mathf.Abs(gesture) > scaleThreshold)
                    {
                        var targetScale = Mathf.Clamp(TransformController.Instance.transform.localScale.x + (gesture * 0.01f), 0, 2f);
                        TransformController.Instance.transform.localScale = Vector3.one * targetScale;
                        PinchScaling?.Invoke();
                        
                        m_TwoFingerDragDelta.inputActionReference.action.Disable();
                    }
                    else
                    {
                        m_TwoFingerDragDelta.inputActionReference.action.Enable();
                    }
                }
            }
        }
        
        private void OnDragDeltaCancelled(InputAction.CallbackContext action)
        {
            m_PinchDelta.inputActionReference.action.Enable();
        }

        private void OnDragDeltaPerformed(InputAction.CallbackContext action)
        {
            if(!action.performed) return;
            if (m_DragCoroutine != null)
            {
                StopCoroutine(m_DragCoroutine);
            }
            StartCoroutine(WaitForEndOfFrameTouch());

            IEnumerator WaitForEndOfFrameTouch()
            {
                yield return m_WaitForEndOfFrame;
                var isPointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1);
                if (!isPointerOverUI)
                {
                    const float moveThreshold = 10f;
                    var gesture = action.ReadValue<Vector2>();

                    //This is when the XZ or Y movement lock applied
                    if (Mathf.Abs(gesture.y) > moveThreshold || Mathf.Abs(gesture.x) > moveThreshold)
                    {
                        Vector3 moveDir = new Vector3(gesture.x > 0 && Mathf.Abs(gesture.x) > moveThreshold ? 1 : gesture.x < 0 && Mathf.Abs(gesture.x) > moveThreshold? -1 : 0, 0, gesture.y > 0 && Mathf.Abs(gesture.y) > moveThreshold ? 1 : gesture.y < 0 && Mathf.Abs(gesture.y) > moveThreshold? -1 : 0) * 0.01f;

                        Move(moveDir);
                        TwoFingerDragging?.Invoke();
                        
                        m_PinchDelta.inputActionReference.action.Disable();
                    }
                    else
                    {
                        m_PinchDelta.inputActionReference.action.Enable();
                    }
                    
                    /*
                    This is a function to move the object and make sure object to snap on the ARPlane
                    if(Mathf.Abs(gesture.y) > moveThreshold || Mathf.Abs(gesture.x) > moveThreshold)
                    {
                        Vector3 cameraForward =
                            Mathf.Abs(gesture.y) > moveThreshold ? navigationCamera.transform.forward : Vector3.zero;
                        Vector3 cameraRight = Mathf.Abs(gesture.x) > moveThreshold ? navigationCamera.transform.right : Vector3.zero;
                        
                        gesture.Normalize();
                    
                        Vector3 moveDir = (cameraRight * gesture.x + cameraForward * gesture.y) * 0.05f;
                    
                        var targetPos = TransformController.Instance.transform.position + moveDir;

                        var raycastPoint = new Vector3(targetPos.x, navigationCamera.transform.position.y + 1f,
                            targetPos.z);
                    
                        var result = Physics.RaycastAll(raycastPoint, Vector3.down, 10f, m_ARPlaneLayerMask);
                    
                        if(result.Length == 0) yield break;
                    
                        TransformController.Instance.transform.position = result[0].point;
                    
                        TwoFingerDragging?.Invoke();
                        
                        m_PinchDelta.inputActionReference.action.Disable();
                    }
                    else
                    {
                        m_PinchDelta.inputActionReference.action.Enable();
                    }
                    
                    */
                }
            }
        }
    }
}
