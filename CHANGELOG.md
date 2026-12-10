# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [2.5.0] - 2026-12-10

### Added
- Instructions for AI coding agents (Codex, Claude Code, Antigravity, Cursor and others): an `AGENTS.md` describing the template's architecture and conventions, and skills in `.agents/skills/` for creating a streaming tool, localizing, and customizing the theme and branding. See `Documentation/project-settings-customization/ai-agent-skills.md`.
- **Tools > Industry Viewer > New Stream Tool** creates a new streaming tool (assembly, controller and UI scripts, panel, prefab, string table and tool asset) and adds it to the streaming submenu or toolbar.
- The Unity Pipeline package (`com.unity.pipeline` 1.0.1), which lets the Unity CLI and AI coding agents connect to the Editor and run commands: compile, read the Console, run tests and make builds.
- Unity AI Desktop (`com.unity.ai.desktop` 0.4.0-exp.4, experimental), the Editor companion for Unity AI Desktop in Unity Hub.
- The OpenXR settings for Android now enable the **Oculus Touch Controller Profile**, for headsets that use Oculus Touch controllers.

### Changed
- The project now uses Unity 6.7 LTS (6000.7.0f1), and requires Unity 6.7 LTS or newer. Packages updated with it include Netcode for GameObjects 3.2.1, Multiplayer Play Mode 3.0.0, XR Interaction Toolkit 3.7.0, AR Foundation, ARCore and ARKit 6.7.1, OpenXR 1.19.0, XR Hands 1.10.0, Android XR (OpenXR) 1.5.0, Input System 6.7.0, Localization 2.0.0, Addressables 4.1.2, URP 17.7.0, Burst 2.0.0, Collections 6.7.0, Unity Cloud Collaboration 1.1.0 and KTX 3.8.0.
- Android builds now use the `Activity` application entry point instead of `GameActivity` (Player Settings and `Assets/Plugins/Android/AndroidManifest.xml`).
- Cross-feature notifications on the controllers are now `public static event` instead of `public static Action` fields. Code that subscribes with `+=` / `-=` is unaffected; code that assigns with `=` or invokes them from outside the declaring class must be updated. Commands that other features invoke (for example `LoadingUIPanel.ShowLoadingPanel`) remain plain `Action` fields.
- Updated Multiplayer Services to 2.4.1 and Authentication to 3.8.1. A failed session join now logs the underlying cause.
- Updated Unity Cloud Assets to 1.11.0, Common to 1.8.1, Data Streaming to 1.17.0 and Deep Linking to 1.3.0, and Services Deployment to 1.7.2.
- Updated Unity AI Assistant (`com.unity.ai.assistant`) to 2.23.0-pre.1.
- Updated App UI to 2.2.6. It ships AI agent skills for App UI components and theming, which the template's skills refer to.
- The streaming tools no longer depend on the VR or AR-passthrough assemblies, and `PlatformServices` provides `ActiveAssetRepository` and `ActiveServiceHttpClient`, which pick the service-account variant in guest mode (internal refactor, no behavioral change).
- Split the five largest controllers into partial-class files by responsibility (internal refactor, no behavioral change).
- Updated Vivox to 16.12.1.
- Updated OpenXR Meta to 2.7.0, which requires AR Foundation 6.6.0, OpenXR 1.18.0 and XR Plugin Management 4.7.0.
- **Tools > XR > Setup Android XR** and **Setup Standalone VR** now turn on **Initialize XR on Startup** for Android, and **Disable XR Setup** turns it off. VR builds start XR on launch; `XRInitializer` starts it only if it isn't running yet. Starting XR from a script with OpenXR 1.18.0 aborted the app on Meta Quest.

### Fixed
- The system virtual keyboard did not appear for text fields on Meta Quest (Horizon OS v2.7 and later).
- In VR, picking an item in a dropdown list on a tool panel (for example the Measure tool's Unit list) closed the list without selecting the item. This works around App UI's outside-click check on world-space panels, in `XRMenuPressWorkaround` (VR builds only).
- In VR, the left controller's Tools submenu showed all its tools in one row centred on the Tools button, so with more than four tools the row ran across the controller menu and covered its buttons. The submenu now starts to the right of the controller menu and wraps into rows of up to six tools.
- A deep link to an asset inside a collection sometimes ended with no asset selected: the asset was selected among the project's top-level assets before the collection had opened, and opening the collection then closed it again. The asset is now selected once its collection's assets have loaded.
- In VR, the controllers' rays passed through the panels and controller menus in the streaming scene. Netcode for Entities 7.1, which Netcode for GameObjects 3.1 depends on, switched physics to script mode and never stepped it, so the panels' colliders stayed where the scene opened (UUM-161486). Netcode for GameObjects is updated to 3.2.1, which brings the fixed Netcode for Entities 7.2, and **Physics Run Mode** in `Assets/NetcodeConfig.asset` is set to **User Controlled**, so Netcode never takes over physics in a project with no networked rigidbodies.
- In Multiplay, switching assets could join the new session twice.
- In Multiplay, joining a session could wait more than 5 minutes when the service didn't set up the session's server, or join a session with no server behind it right after its last player left. Each join attempt is now limited to 60 seconds and checks that the session's network started, and a failed attempt is retried once before an error is shown.
- A `NullReferenceException` in `NetworkPlayerController` after leaving the streaming scene in a Multiplay session.
- A WebGL compile error caused by an ambiguous `AuthenticationState` reference in `VivoxWebInitializer`.

## [2.4.0] - 2026-07-28

### Added
- Metadata is now shown in a second tab within the Hierarchy tool panel, driven by the current hierarchy/3D selection (desktop and VR).
- Double-click a Hierarchy entry to zoom-to-focus the selected object (when the asset provides per-instance geometry bounds).
- The streaming tool panel can now be resized in VR by dragging its edge handle (works with controllers and hand-tracking), matching the desktop/tablet resize.
- Clicking a collaboration comment or its 3D annotation marker now focuses the camera to the viewpoint saved with the annotation (position, orientation, and field of view), matching the Unity Asset Manager web viewer. Works in orbit/fly/walk navigation and VR.
- In multi-model layouts, a spatial annotation (its 3D marker and saved camera viewpoint) now anchors to the specific model it was placed on and follows that model when it is moved, including across saved-layout reloads and multiplayer sessions; annotations on the primary model, and existing annotations, continue to behave as before.
- Annotation comments now support @-mentions: type `@` in the comment, reply, or edit composer to search your organization's members and tag them. Mentions are highlighted in the composer and stored in the Unity Cloud mention format, so the tagged member is notified and the mention renders correctly in the Asset Manager web viewer. Works with mouse and touch, hardware keyboards (arrow keys + Enter to pick a suggestion, including iPad keyboard covers), on-screen keyboards on tablets, and the system keyboard on VR headsets.
- A **Reduce Z-Fighting** setting in the **Rendering** section of the in-app settings, in the streaming scene (desktop, mobile and VR), reduces the flicker where surfaces from different parts of a model overlap, such as a floor slab and its finish. It is on by default, with a strength slider.

### Changed
- Retired the standalone Metadata tool; its functionality is now integrated into the Hierarchy tool.
- Annotation viewpoints are now stored and restored in the model's local space (consistent with the annotation marker and the web viewer) instead of world space, so saved camera views stay correct when the model is moved, rotated, or scaled.
- The file browsers for desktop (StandaloneFileBrowser) and mobile (NativeFilePicker) are now included in `Assets/Plugins` instead of being installed from OpenUPM and GitHub, and the OpenUPM scoped registry is removed from `manifest.json`. The project no longer needs access to OpenUPM or GitHub, which some company networks block.
- Updated Unity Cloud Data Streaming to 1.16.1 and Deep Linking to 1.2.0.

### Fixed
- Opening a resolved annotation thread from the streaming scene's annotation tool now shows the full conversation (the thread's resolution entry silently aborted the list population).
- Streaming leaked materials: `CrossSectionMaterial.Dispose` didn't destroy the material it had copied, so memory grew as tiles loaded and unloaded during long sessions.
- Cancelling a file dialog on macOS or Linux added an empty attachment.

## [2.3.1] - 2026-06-29

### Changed
- Refactored the Mobile AR and VR camera passthrough controllers to share a common `ARPlacementNavigationOption` base class, removing duplicated transform and surface-placement logic (internal refactor, no behavioral change).
- Refactored the Fly, Orbit and Walk camera navigation options to share a common `StandardCameraNavigationOption` base class, centralising their shared navigation-option lifecycle (internal refactor, no behavioral change).
- Reduced duplicated UI code by sharing the streaming tool-panel update logic, the navigation home-button and sensitivity-slider wiring, and the Vivox microphone-button setup across their respective controllers (internal refactor, no behavioral change).
- Reduced duplicated logic across the in-experience streaming tools by sharing the world-space-UI raycast occlusion check and the transform-gizmo handler wiring on `StreamToolControllerBase`, and added shared `UIUtility` helpers for stylesheet add/remove and the EventSystem-refresh workaround (internal refactor, no behavioral change).

### Fixed
- Fixed the VR transform-gizmo free-rotate handle using the controller's world position instead of its pointing direction, which caused erratic rotation.
- Various bug fixes across asset browsing, streaming tools, collaboration, multiplayer, VR, and deep linking (mainly null-reference and runtime-exception guards).
- Fixed several event-subscription and resource leaks.
- General stability and memory improvements.

## [2.3.0] - 2026-05-15
### Added
- Ability to pin certificate in a VPC environment.
- Log Console UI panel in In-App Settings.

### Changed
- Migrated Collaboration feature to `com.unity.cloud.collaboration` v0.5.0: updated all API calls to use reference-based overloads.
- Updated Unity Cloud packages.

### Fixed
- `NullReferenceException` in `PlatformServices.IsUserLoggedIn` caused by destruction order when stopping the editor.
- `NullReferenceException` in `AddModelToolUIController.OnDestroy` when `SharedUIManager` singleton was already destroyed.
- Faulted-task `AggregateException` risk in `CollaborationController.HandleRequest` by guarding with `IsCompletedSuccessfully` before accessing `.Result`.
- Null annotation list crash in `CollaborationUIBase.OnAnnotationLoaded`.
- AR Placement bugs.
- Various VR/XR UI fixes.

## [2.2.1] - 2026-04-02
### Fixes
- Fixed on the duplication of the sample folders

## [2.2.0] - 2026-03-31
### Added
- Support Android XR deployment.
- Interaction tool for interact object with 3D data streaming.

## [2.1.0] - 2026-02-06
### Fixes
- Addressed many minor bugs and applied general performance improvements across the application.

### Changed
- Support for WebGL platform
- Update Unity Cloud Packages
- Update Unity Editor Version

## [2.0.0] - 2025-11-17
### Fixes
- Addressed many minor bugs and applied general performance improvements across the application.

### Added
- Asset Creation for 3D data streaming.
- Deep Linking to share current asset or viewing sessions.
- Collaboration: Added comments on assets and 3D annotation.
- Sample Environments for viewing assets in pre-configured 3D settings.
- Support for Standalone VR (e.g., Meta Quest 3) with a new UI/UX design.
- Camera Passthrough support for Meta Quest 3 devices.
- Measurement tool for distance between two points.
- Cross-Section Cut tool for viewing model cross-sections.

## [1.0.2] - 2025-08-07

### Changed
- Fixed Resource Limiter only apply in WebGL

## [1.0.1] - 2025-06-12

### Changed
- Removed Git LFS


## [1.0.0] - 2025-06-03

### Added
- First version of the Industry Viewer Template
