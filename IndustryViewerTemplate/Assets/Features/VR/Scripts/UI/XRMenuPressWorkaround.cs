using System.Collections.Generic;
using Unity.AppUI.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.Industry.Viewer.VR
{
#if VR_MODE
    // Workaround for App UI dropdown lists (and other App UI menus) that close without selecting when an item is
    // picked with an XR controller ray on a tool panel.
    //
    // When a menu is open, App UI's MenuBuilder treats every pointer press as a possible click outside the list: it
    // calls panel.Pick(evt.position) and closes the list (DismissType.OutOfBounds) if the picked element isn't inside
    // it. The VR world-space UI documents share one UI Toolkit panel (they use the same PanelSettings), so for a
    // tracked-device press that pick can land in another document (for example the XR Panel behind a tool panel).
    // The list then closes on the press, before the release that would select the item.
    //
    // This turns App UI's outside-click check off for a press that lands inside an open menu, and back on for the
    // next press outside it, so clicking outside a list still closes it. It runs before MenuBuilder's own check:
    // both are trickle-down PointerDown callbacks on the panel's visual tree, and this one is registered first.
    //
    // Remove it once App UI's outside-click check works on world-space panels.
    sealed class XRMenuPressWorkaround : MonoBehaviour
    {
        const float k_ScanInterval = 1f;

        readonly HashSet<IPanel> m_Panels = new();
        MenuBuilder m_SuspendedMenu;
        float m_NextScan;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(XRMenuPressWorkaround));
            DontDestroyOnLoad(go);
            go.AddComponent<XRMenuPressWorkaround>();
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextScan) return;
            m_NextScan = Time.unscaledTime + k_ScanInterval;

            // UI documents can appear with each scene; hook every panel once.
            foreach (var document in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var panel = document.rootVisualElement?.panel;
                if (panel == null || !m_Panels.Add(panel)) continue;
                panel.visualTree.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            }
        }

        void OnPointerDown(PointerDownEvent evt)
        {
            var menu = FindMenu(evt.target as VisualElement);

            if (m_SuspendedMenu != null && m_SuspendedMenu != menu)
            {
                m_SuspendedMenu.SetOutsideClickDismiss(true);
                m_SuspendedMenu = null;
            }

            if (menu != null && menu.outsideClickDismissEnabled)
            {
                menu.SetOutsideClickDismiss(false);
                m_SuspendedMenu = menu;
            }
        }

        // An open menu's view element holds its MenuBuilder in userData. That view fills the panel behind the list,
        // so a press that targets the view itself is outside the list.
        static MenuBuilder FindMenu(VisualElement element)
        {
            for (var e = element; e != null; e = e.parent)
            {
                if (e.userData is MenuBuilder menu) return e == element ? null : menu;
            }
            return null;
        }
    }
#endif
}
