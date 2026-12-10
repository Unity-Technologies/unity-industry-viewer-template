using System;
using UnityEngine.UIElements;

namespace Unity.Industry.Viewer.Streaming.Measurement
{
    // Lets the VR assembly show the Measure Tool's panels in its own XR panels, without the
    // Measure Tool referencing VR. MeasurementVRPanels (VR assembly) fills these at startup;
    // they are only called from VR_MODE code, and are null in a build without the VR assembly.
    public static class MeasurementPanelHooks
    {
        /// Shows the save-dialog content in an XR panel. The callback receives the panel's root
        /// element once it is shown. Returns an action that dismisses the panel.
        public static Func<VisualElement, Action<VisualElement>, Action> ShowSavePanel;

        /// Shows a warning toast with the given message.
        public static Action<string> ShowWarningToast;
    }
}
