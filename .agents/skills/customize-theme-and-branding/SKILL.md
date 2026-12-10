---
name: customize-theme-and-branding
description: Use when changing how the Industry Viewer Template looks - company logo, background image, colors, accent color, light or dark theme, fonts, spacing, or the look of a single screen or tool - or when a style change shows on desktop but not in VR (or the other way round), or does not show at all. Covers where the template's UI Toolkit and App UI styling lives, how desktop and VR themes differ, and how to check a change in both.
---

# Customize the theme and branding

All UI is **UI Toolkit** (UXML + USS) styled by the **App UI** package (`com.unity.dt.app-ui`).
There is no uGUI Canvas styling to change. Edit UXML in UI Builder where possible; UXML and USS
are text, but UI Builder keeps asset references (images, templates) valid.

## App UI's own skills

This skill covers where the template's styling lives. For **how App UI theming works** (its USS
variables and design tokens, custom themes, dark/light mode, scale, BEM naming), use the skills that
ship with the App UI package:

- `app-ui-theming`: themes, USS variables, colors, typography, spacing, icons.
- `app-ui`: App UI components and UXML in general.

If your agent hasn't loaded them, read them from the package:
`IndustryViewerTemplate/Library/PackageCache/com.unity.dt.app-ui@*/Plugins~/skills/<skill>/SKILL.md`
(the folder exists once Unity has opened the project). Claude Code users can also install them
from **Window > Package Manager > App UI > AI Agent Skills**. Where they disagree with this skill
about *this* project's files, this skill wins.

## Where the look comes from

```
PanelSettings.asset   --themeUss-->  ExampleTheme - Non-VR.tss  (desktop, mobile, WebGL)
PanelSettingsVR.asset --themeUss-->  ExampleTheme - VR.tss      (VR)
                                         |
              each imports, in order:    App UI.tss (App UI's components and variables)
                                         Icons.uss  (App UI icons)
                                         Assets/UI/Shared.uss          (both platforms)
                                         Assets/UI/Non-VR Style.uss  or  Assets/UI/VR Style.uss
```

- Panel settings and themes: `Assets/UI Toolkit/`.
- Shared and platform styles: `Assets/UI/`.
- Each feature and tool also has its own USS next to its UXML (`Assets/Features/<Feature>/UI/`,
  `Assets/Streaming Tool/<Tool>/UI/`).

**Desktop and VR are separate.** A change in `Non-VR Style.uss` does not reach VR, and the reverse.
Put a change that should apply everywhere in `Shared.uss` (or in both theme files), and check both.

## Common changes

- **Logo:** `Assets/Features/Identity/UI/Identity.uxml`, the element's **Background > Image**.
- **Background image:** `Assets/UI/Background.uxml` (the image is `Assets/UI/Textures/Background.png`).
  Replacing the PNG keeps every reference; a new file must be assigned in UI Builder.
- **Colors and accent:** App UI components read CSS variables (for example
  `--appui-alias-actions-accent-background-color-default`, used in
  `Assets/Streaming Tool/Environment Tool/UI/Environments Style.uss`). Override variables in
  `Shared.uss` (or a platform USS) instead of restyling each component, so every App UI control
  changes consistently. App UI's own variables are listed in its theme files under
  `Packages/com.unity.dt.app-ui/PackageResources/Styles/`.
- **Light or dark:** the root App UI `Panel` (`Assets/UI/UIMain.uxml`, `root-panel`) uses App UI's
  default theme. App UI's `Panel` has a `theme` attribute (for example `dark`, `light`); check the
  App UI documentation for the installed version before relying on a value.
- **Fonts:** `Assets/UI Toolkit/UITK Text Settings.asset` (default font and the fallback fonts that
  cover CJK and Arabic). Keep those fallbacks when changing the main font, or other languages show
  empty boxes.
- **A single screen or tool:** edit that feature's own USS, and scope selectors to its elements, so
  the change can't leak into other screens.

Keep both theme files' `@import` order: later imports override earlier ones, which is how the
template's styles override App UI's.

## Check it

Report each as done or not done.

1. No USS/UXML import errors in the Console (a bad selector or `url()` is only reported there).
2. Play mode on a non-VR scene (`Assets/Scenes/Main.unity`, then `Streaming.unity` with a model
   open): every screen you touched, including popups, menus and tool panels.
3. The VR scenes (`Main VR.unity`, `Streaming VR.unity`): the same screens. In VR, text and
   contrast need to hold at a distance; check on a headset if colors or font sizes changed.
4. If text changed size: a long translation (German, Finnish) still fits.
5. Mobile or WebGL, if the project ships them: a narrow window in the Game view.

Reference: the template's documentation page "Customize the Industry Viewer Template"
(`Documentation/project-settings-customization/customize-the-industry-viewer-template.md`) and
App UI's styling documentation.

Last verified against: Industry Viewer Template 2.4.0, Unity 6000.3, App UI 2.2.
