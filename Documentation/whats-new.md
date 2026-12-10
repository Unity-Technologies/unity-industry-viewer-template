# What's new in the Industry Viewer Template

## Industry Viewer Template 2.5

Industry Viewer Template 2.5 moves to Unity 6.7 LTS, adds help for developers who customize the template with AI coding agents, and makes VR and multiplayer more reliable.

### Unity 6.7 LTS

The template now uses Unity 6.7 LTS (6000.7.0f1) and requires Unity 6.7 LTS or newer. The packages that come with Unity 6.7 are updated too; the changelog lists them.

### Help for AI coding agents

The project now includes instructions for AI coding agents such as Codex, Claude Code, Antigravity and Cursor: an `AGENTS.md` file that describes the template's architecture and conventions, and skills for creating a streaming tool, localizing the template, and customizing its theme and branding. A new **Tools** > **Industry Viewer** > **New Stream Tool** menu creates the files for a new streaming tool and adds it to the streaming UI, with or without an agent. For more information, refer to [Use AI coding agents with the Industry Viewer Template](project-settings-customization/ai-agent-skills.md).

The project also includes the Unity Pipeline package, which lets the Unity CLI and AI coding agents connect to the Editor and run commands, and the Unity AI Assistant and Unity AI Desktop packages.

### VR and multiplayer fixes

* On Meta Quest with Horizon OS v2.7 or later, the system keyboard now appears for text fields.
* In VR, picking an item in a dropdown list on a tool panel selects it, and the Tools submenu wraps into rows beside the controller menu.
* In multiplayer, each attempt to join a session is limited to 60 seconds and retried once before an error is shown.

### Upgrade notes for developers

* The project now uses Unity 6.7 LTS (6000.7.0f1), and requires Unity 6.7 LTS or newer. The packages that come with Unity 6.7 are updated too; the changelog lists them.
* Android builds now use the `Activity` application entry point instead of `GameActivity`, which fixes the system keyboard not appearing for text fields on Meta Quest.
* Cross-feature notifications on the controllers are now `public static event` fields. Code that subscribes with `+=` and `-=` is unaffected; code that assigns them with `=` or raises them from outside their class must be updated.

For the full list of changes, refer to the [changelog](../CHANGELOG.md).

## Industry Viewer Template 2.4

Industry Viewer Template 2.4 brings richer annotations, metadata in the Hierarchy panel, and a setting that reduces z-fighting.

### Metadata in the Hierarchy panel

The metadata of the current selection is now shown in a second tab of the **Hierarchy** panel, on desktop and in VR, and replaces the separate Metadata tool. Double-click an entry in the hierarchy to focus the camera on that part (when the asset provides per-part bounds). For more information, refer to [Hierarchy](get-started/in-app-controls-and-navigation.md#hierarchy).

### Annotation improvements

* Select a comment or its annotation marker to move the camera to the viewpoint saved with the annotation, as in the Unity Asset Manager web viewer.
* In layouts with several models, an annotation stays attached to the model it was placed on when that model is moved, including after reloading a saved layout and in multiplayer sessions.
* Type `@` in a comment to mention a member of your organization, who is then notified. For more information, refer to [Annotation](get-started/in-app-controls-and-navigation.md#annotation).

### Resizable tool panel in VR

In VR, drag the edge of the tool panel to resize it, with controllers or hand tracking, as you can on desktop and tablets.

### Reduce z-fighting

Where surfaces from different parts of a model overlap, such as a floor slab and its finish, they can flicker as the camera moves. The **Reduce Z-Fighting** setting, in the **Rendering** section of the in-app settings in the streaming scene, reduces this flicker. It's on by default, and a slider sets its strength. It works on desktop, mobile and VR.

### Upgrade notes for developers

* The desktop and mobile file browsers are now included in `Assets/Plugins`, so the project no longer installs packages from OpenUPM or GitHub, which some company networks block.

## Industry Viewer Template 2.0

Industry Viewer Template 2.0 introduces several new features and improvements to enhance the user and developer experience.

### Add local assets to the Industry Viewer Template

You can now add local 3D assets directly to the Industry Viewer Template without needing to upload them to Unity Cloud. This feature allows for quicker testing and iteration during development. For more information, refer to [Understand the login and asset selection process](get-started/login-and-asset-selection.md#add-a-new-asset).

### Asset comments and collaboration

You can now add comments to assets directly within the Industry Viewer Template. Users can collaborate by leaving feedback, attaching files, and viewing comment threads in real time. This feature syncs with Unity Asset Manager to ensure all users have access to the latest discussions. For more information, refer to [Understand the login and asset selection process](get-started/login-and-asset-selection.md#add-comments-to-assets).

You can also add annotations directly onto 3D assets in the scene, making it easier to highlight specific areas of interest or concern during reviews.

### Toolbox enhancements

A new **Toolbox** option is available to users, providing access to additional tools for interacting with 3D assets. The toolbox includes:

* Measurement tool: Measure distances between points in the 3D scene.
* Cross-section tool: Create cross-sectional views of 3D assets for better internal visualization.
* Change environments: Swap between different environments to view assets in various settings and lighting conditions.

For more information, refer to [Explore the Tool Options menu](get-started/tool-options.md).

### Link sharing

You can now generate shareable links to specific assets or scenes within the Industry Viewer Template. This feature allows users to share their work with colleagues or clients for review and collaboration. For more information, refer to [in-app-controls-and-navigation.md](get-started/in-app-controls-and-navigation.md#share).

### Wireframe mode

A new wireframe mode has been added, allowing users to view a wireframe representation of 3D assets. This mode is useful for analyzing the geometry and structure of assets. For more information, refer to [Wireframe mode](project-settings-customization/feature-management/wireframe-mode.md).

### XR Passthrough support

The Industry Viewer Template now supports XR Passthrough, enabling users to view 3D assets in augmented reality using compatible XR devices. This feature enhances the immersive experience and allows for better spatial understanding of assets. For more information, refer to [In-app controls and navigation](get-started/in-app-controls-and-navigation.md#xr-support).