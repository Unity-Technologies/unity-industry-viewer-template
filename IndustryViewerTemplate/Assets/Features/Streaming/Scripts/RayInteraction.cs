using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.Industry.Viewer.Streaming
{
    // Ray-based pointer input (an XR controller or hand ray), with no dependency on XR packages.
    //
    // Tools subscribe here instead of to the VR assembly's VRInteractionController, so a tool's
    // assembly does not have to reference VR. VRInteractionController (VR assembly) produces the
    // input: it calls the Raise* methods and listens to SubscribersChanged to know which input it
    // needs to watch. With no VR in the build nothing raises these events, so subscribing is a no-op.
    //
    // The int passed with each ray identifies its source (one per controller/hand), so a tool can
    // tell two hands apart.
    public static class RayInteraction
    {
        static event Action<Ray, int> OnSingleActivate;
        static event Action<Ray, bool, int> OnPressActivate;
        static event Action<Ray, int> OnDoubleActivate;
        static event Action<Ray, int> OnControllerMoved;

        static readonly Dictionary<MonoBehaviour, Action<Ray, int>> s_SingleActivateSubscribers = new();
        static readonly Dictionary<MonoBehaviour, Action<Ray, bool, int>> s_PressActivateSubscribers = new();
        static readonly Dictionary<MonoBehaviour, Action<Ray, int>> s_DoubleActivateSubscribers = new();
        static readonly Dictionary<MonoBehaviour, Action<Ray, int>> s_ControllerMovedSubscribers = new();

        /// Raised when the set of single/press/double-activate subscribers changes from or to empty,
        /// so the input producer can start or stop watching that input.
        public static event Action SubscribersChanged;

        public static bool HasSingleActivateSubscribers => s_SingleActivateSubscribers.Count > 0;
        public static bool HasPressActivateSubscribers => s_PressActivateSubscribers.Count > 0;
        public static bool HasDoubleActivateSubscribers => s_DoubleActivateSubscribers.Count > 0;
        public static bool HasControllerMovedSubscribers => s_ControllerMovedSubscribers.Count > 0;

        /// Drops every single/press/double-activate subscriber. Called by the input producer when it
        /// is destroyed (scene unload), so stale subscribers from the old scene are not kept.
        public static void ClearActivateSubscribers()
        {
            s_SingleActivateSubscribers.Clear();
            s_PressActivateSubscribers.Clear();
            s_DoubleActivateSubscribers.Clear();
            OnSingleActivate = null;
            OnPressActivate = null;
            OnDoubleActivate = null;
        }

        public static void SubscribeSingleActivate(MonoBehaviour subscriber, Action<Ray, int> action) =>
            Subscribe(s_SingleActivateSubscribers, subscriber, action, a => OnSingleActivate += a, true);
        public static void UnsubscribeSingleActivate(MonoBehaviour subscriber) =>
            Unsubscribe(s_SingleActivateSubscribers, subscriber, a => OnSingleActivate -= a, true);

        public static void SubscribePressActivate(MonoBehaviour subscriber, Action<Ray, bool, int> action) =>
            Subscribe(s_PressActivateSubscribers, subscriber, action, a => OnPressActivate += a, true);
        public static void UnsubscribePressActivate(MonoBehaviour subscriber) =>
            Unsubscribe(s_PressActivateSubscribers, subscriber, a => OnPressActivate -= a, true);

        public static void SubscribeDoubleActivate(MonoBehaviour subscriber, Action<Ray, int> action) =>
            Subscribe(s_DoubleActivateSubscribers, subscriber, action, a => OnDoubleActivate += a, true);
        public static void UnsubscribeDoubleActivate(MonoBehaviour subscriber) =>
            Unsubscribe(s_DoubleActivateSubscribers, subscriber, a => OnDoubleActivate -= a, true);

        // Controller movement is always produced, so it does not raise SubscribersChanged.
        public static void SubscribeControllerMoved(MonoBehaviour subscriber, Action<Ray, int> action) =>
            Subscribe(s_ControllerMovedSubscribers, subscriber, action, a => OnControllerMoved += a, false);
        public static void UnsubscribeControllerMoved(MonoBehaviour subscriber) =>
            Unsubscribe(s_ControllerMovedSubscribers, subscriber, a => OnControllerMoved -= a, false);

        public static void RaiseSingleActivate(Ray ray, int sourceId) => OnSingleActivate?.Invoke(ray, sourceId);
        public static void RaisePressActivate(Ray ray, bool pressed, int sourceId) => OnPressActivate?.Invoke(ray, pressed, sourceId);
        public static void RaiseDoubleActivate(Ray ray, int sourceId) => OnDoubleActivate?.Invoke(ray, sourceId);
        public static void RaiseControllerMoved(Ray ray, int sourceId) => OnControllerMoved?.Invoke(ray, sourceId);

        static void Subscribe<T>(Dictionary<MonoBehaviour, T> subscribers, MonoBehaviour subscriber, T action,
            Action<T> add, bool notify)
        {
            if (!subscribers.TryAdd(subscriber, action)) return;
            add(action);
            if (notify) SubscribersChanged?.Invoke();
        }

        static void Unsubscribe<T>(Dictionary<MonoBehaviour, T> subscribers, MonoBehaviour subscriber,
            Action<T> remove, bool notify)
        {
            if (!subscribers.Remove(subscriber, out var action)) return;
            remove(action);
            if (notify) SubscribersChanged?.Invoke();
        }
    }
}
