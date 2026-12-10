using System;
using Unity.AppUI.Core;
using Unity.AppUI.UI;
using Unity.Industry.Viewer.Streaming.Measurement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.Industry.Viewer.VR
{
    // Supplies the Measure Tool's VR panels through MeasurementPanelHooks, so the Measure Tool
    // assembly does not reference VR (VR references the tool instead).
    static class MeasurementVRPanels
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Register()
        {
            MeasurementPanelHooks.ShowSavePanel = ShowSavePanel;
            MeasurementPanelHooks.ShowWarningToast = ShowWarningToast;
        }

        static Action ShowSavePanel(VisualElement content, Action<VisualElement> onShown)
        {
            var panel = new XRPanel.CustomXRPanel(string.Empty);
            XRPanel.Build(panel, content).SetBackground(true).SetCloseButton(false).Build();
            panel.Shown += OnShown;
            panel.Show();
            return panel.Dismiss;

            void OnShown(XRPanel.CustomXRPanel shownPanel)
            {
                shownPanel.Shown -= OnShown;
                onShown?.Invoke(shownPanel.UIDocument.rootVisualElement);
            }
        }

        static void ShowWarningToast(string message)
        {
            var toast = XRToastPanel.Build(message, NotificationDuration.Long)
                .SetStyle(NotificationStyle.Warning);
            toast.Show();
        }
    }
}
