---
name: create-stream-tool
description: Use when adding a new in-experience tool to the Industry Viewer Template's streaming scene (the tools users open while exploring a streamed 3D model, like Measure, Section Cut or Environment), or when a new tool does not appear in the toolbar or submenu, opens an empty panel, or shows no name. Covers creating the tool with the New Stream Tool menu, writing its logic and UI in the template's conventions, making it work in VR and in Multiplay sessions, and checking it in the Editor.
---

# Create a streaming tool

A streaming tool is a feature users open from the streaming scene's toolbar or its "more tools"
submenu while exploring a model. Every tool is the same five pieces; let the Editor create them
instead of writing Unity assets by hand.

| Piece | What it is | Created by |
|---|---|---|
| Assembly | `Unity.Industry.Viewer.Streaming.<Name>` asmdef in `Assets/Streaming Tool/<Name> Tool/` | the menu |
| Controller + UI controller | `<Name>ToolController` (`StreamToolControllerBase`) and `<Name>ToolUIController` (`StreamToolUIBase`) on one prefab | the menu, then you |
| Panel | `UI/<Name> Panel.uxml` + `UI/<Name> Style.uss`; the panel's **first child** is what the tool panel shows | the menu, then you |
| Tool asset | `<Name> Tool.asset` (`StreamingToolAsset`): localized name, icon, prefab, optional scene listener, resizable panel | the menu |
| Registration | the tool asset in `SubTool.prefab` (submenu) or in `StreamToolsController` in **both** `Streaming.unity` and `Streaming VR.unity` (toolbar) | the menu |

**Why not hand-write them:** prefabs, ScriptableObjects, string tables and scene edits are YAML that
reference other assets by GUID. A hand-written one usually imports but points at nothing, and the
tool silently never appears.

## 1. Create the tool

Ask the user for: the tool's name, **Submenu** (default; touches no scene) or **Toolbar** (its own
button; edits and saves both Streaming scenes, so they must have no unsaved changes), an icon, and
whether the panel should be resizable.

Then either:

- **The user runs it:** Unity menu **Tools > Industry Viewer > New Stream Tool...**, fill in the
  fields, **Create**. Unity recompiles; the Console then logs `[New Stream Tool] Created '<Name>' ...`.
- **You drive the Editor** (only if this environment can run C# in the open Editor, for example with
  the `unity` CLI and the `com.unity.pipeline` package):
  1. `NewStreamToolCreator.Create("<Name>", StreamToolPlacement.Submenu)` (namespace
     `Unity.Industry.Viewer.Streaming.Editor`).
  2. Wait until the script compile finishes. Do it in **one** command that blocks, not by checking the
     status once per step; a compile can take minutes. With the `unity` CLI:
     ```bash
     sleep 5; until unity command --project-path IndustryViewerTemplate console status 2>/dev/null | grep -q '"compiling":false'; do sleep 5; done
     ```
  3. `NewStreamToolCreator.ResumePendingJob()`. A background Editor may not tick, so call it rather
     than waiting for it to run by itself; it returns what it did, or why it could not. If it says the
     scripts have not compiled yet, read the Console's errors, fix them, and wait again.

Use the same blocking wait after every recompile in this skill.

It runs in two phases because the prefab needs the new script types, which exist only after Unity
compiles them. If the scripts do not compile, the second phase waits until they do.

Besides the tool folder, expect changes in `Assets/Features/Streaming/SubTool.prefab` or the two
Streaming scenes, and in `Assets/AddressableAssetsData/AssetGroups/Localization-*.asset` (the new
string tables must be addressable to load at runtime). All of them belong in the commit.

Source of truth for this step: `Assets/Features/Streaming/Editor/NewStreamToolCreator.cs`.

## 2. Implement it

Read an existing tool before writing one:
- **Environment Tool**: the simplest complete tool, including a scene listener.
- **Measure Tool**: interacting with the model, VR panels through hooks.
- **Hierarchy Tool**: syncing state in Multiplay sessions.

Conventions (see `AGENTS.md` for the full set):
- **Logic in the controller, UI in the UI controller.** The controller raises `ToolOpened` /
  `ToolClosed` from `OnToolOpened` / `OnToolClosed`; keep those calls.
- **Lifetime:** the tool prefab is instantiated when the tool is selected and destroyed when another
  tool is selected. `InitializeUI` runs each time the panel opens; `UninitializeUI` must undo every
  subscription it made. State that must outlive the tool belongs in a **scene listener**: a prefab
  set on the tool asset's `sceneListener`, instantiated once when the streaming scene starts
  (see `EnvironmentToolSceneListener`).
- **Cross-feature communication** through static events on the owning controller
  (`public static event Action<T>` for notifications), subscribed in `Awake`/`OnEnable` and
  **unsubscribed in `OnDestroy`**. Don't add direct references to other features' components.
- **Unity Cloud access** only through `PlatformServices` (`Assets/Features/Shared/PlatformServices.cs`);
  never create SDK clients in the tool.
- **Panel UI** uses App UI components in the panel UXML. For App UI's components, UXML and
  styling, read the `app-ui` skill that ships with the package
  (`IndustryViewerTemplate/Library/PackageCache/com.unity.dt.app-ui@*/Plugins~/skills/app-ui/SKILL.md`).
  The template doesn't use App UI's MVVM, Redux or navigation systems; follow this project's
  Controller/UIController pattern instead.
- **Text** shown to users comes from the tool's string table (`Localization/<Name> Tool`), not
  literals. See the `localize-the-template` skill.
- **Picking the model:** follow `InteractionToolController.RaycastStreamingModel`. On desktop,
  `InteractionController.SubscribeTap` already ignores clicks on the screen-space UI; on the VR ray
  path, also reject hits behind world-space UI with `WorldSpaceUiBlocksRay` from
  `StreamToolControllerBase`.
- **Async results:** a model raycast completes later. Ignore a result that arrives after the tool
  closed (`this == null`) or after the user reset the tool.
- **Measurements:** compute in world space, and show them in the user's units the way the Measure
  tool does (metric or imperial by region, see `Measure Tool/Scripts/MeasureUnit.cs`), not a
  hard-coded `" m"`.

## 3. VR and Multiplay

Both are compile-time toggles (scripting define symbols in Player Settings). Code that does not
compile in one configuration breaks that build even if the current one is clean.

- **`VR_MODE`:** the same tool runs in `Streaming VR.unity`, where its panel is hosted in an XR
  panel and input comes from controllers or hands. Keep VR-only code inside `#if VR_MODE`. **The
  tool's assembly must not reference the VR assembly**; when VR needs to show its own UI for the
  tool, use the hooks pattern: a static class of delegates in the tool
  (`Assets/Streaming Tool/Measure Tool/Scripts/MeasurementPanelHooks.cs`) that the VR assembly fills
  at startup (`Assets/Features/VR/Scripts/UI/MeasurementVRPanels.cs`).
- **`ENABLE_MULTIPLAY`:** if other participants should see the tool's state, sync it with a
  Netcode `NetworkBehaviour` inside `#if ENABLE_MULTIPLAY`, as
  `Assets/Streaming Tool/Hierarchy Tool/Scripts/HierarchyToolNetworkObject.cs` does. Add the
  Multiplay and Netcode assembly references only then.

## 4. Check it

Report each item as done or not done; don't claim the tool works from a clean compile alone.

1. The Unity Console has no compile errors.
2. Enter Play mode, log in, open a model: the tool appears with its name and icon, opens its panel,
   and closes. Select another tool and come back: no errors, no duplicated UI or event handlers.
3. In `Streaming VR.unity` (a VR build, or the XR Device Simulator in the Editor), the tool opens.
   The XR Device Simulator only clicks UI with the mouse; checking interaction with the model needs a headset.
4. If you added `#if VR_MODE` or `#if ENABLE_MULTIPLAY` code: toggle that define in
   **Project Settings > Player > Scripting Define Symbols**, or switch to a platform that has it, and
   compile again, then switch back and compile once more. Each is a full recompile: wait with the
   blocking command from section 1, and confirm Player Settings show no change afterwards.
5. Translations: every locale shows the English name until it is translated (see `localize-the-template`).

## Removing a tool

Delete its entry from `SubTool.prefab` or from both scenes' `StreamToolsController` first, then the
`Assets/Streaming Tool/<Name> Tool` folder. Deleting only the folder leaves a missing reference in
that list.

Last verified against: Industry Viewer Template 2.4.0, Unity 6000.3.
