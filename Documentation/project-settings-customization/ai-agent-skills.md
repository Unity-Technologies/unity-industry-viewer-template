# Use AI coding agents with the Industry Viewer Template

The Industry Viewer Template includes instructions for AI coding agents, such as Codex, Claude Code, Antigravity and Cursor, so they can help you change the template the way it is built.

## What's included

| File or folder | Purpose |
| :---- | :---- |
| `AGENTS.md` | The template's architecture and coding conventions, for any agent. |
| `.agents/skills/` | Task-specific instructions (skills) in the [Agent Skills](https://agentskills.io) format. |
| `.claude/CLAUDE.md` and `.claude/skills/` | Entry points for Claude Code, which point to `AGENTS.md` and `.agents/skills/`. |

The skills are:

| Skill | Use it to |
| :---- | :---- |
| `create-stream-tool` | Add a new tool to the streaming scene, next to tools such as Measure and Section Cut. |
| `localize-the-template` | Add a language, or add or change text that users see. |
| `customize-theme-and-branding` | Change the logo, background, colors, theme or fonts. |

The App UI package, which the template's UI is built with, includes its own skills for App UI components and theming. The template's skills refer agents to them. To install them for Claude Code, select **Window** > **Package Manager** > **App UI**, and in the **AI Agent Skills** section select **Install All**. Other agents read them from the package folder.

## Use the skills

Open the repository root (the folder that contains `AGENTS.md`, not `IndustryViewerTemplate/`) in your agent, and describe the task, for example "Add a streaming tool that measures the angle between two faces". The agent picks the matching skill from its description. Codex and Antigravity read `.agents/skills/`; Claude Code reads `.claude/skills/`.

Agents can't create Unity assets such as prefabs reliably, so some steps happen in the Unity Editor. The agent tells you when you need to do something in the Editor.

## Create a stream tool from the Editor

The `create-stream-tool` skill relies on an Editor menu that you can also use without an agent:

1. Select **Tools** > **Industry Viewer** > **New Stream Tool**.
2. Enter a name, and choose where the tool appears:
   * **Submenu**: in the submenu of additional tools.
   * **Toolbar**: as its own button in the streaming toolbar. This option edits and saves the **Streaming** and **Streaming VR** scenes, so save any changes to them first.
3. Optionally, choose an icon and whether users can resize the tool panel.
4. Select **Create**.

Unity compiles the new scripts, then creates the tool's prefab, string table and tool asset under **Assets** > **Streaming Tool**, and adds the tool to the streaming UI. The Console shows the result. Implement the tool's logic in its controller script and its UI in its UI controller script and panel UXML.

## Additional resources

* [Customize the Industry Viewer Template](customize-the-industry-viewer-template.md)
* [Localize your project](feature-management/localization.md)
