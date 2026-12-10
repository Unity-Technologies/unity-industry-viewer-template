---
name: localize-the-template
description: Use when adding a language to the Industry Viewer Template, translating or changing any text users see, adding new text to a feature or tool, or when text shows a key, an empty label, English in another language, or empty boxes instead of characters (Chinese, Japanese, Korean, Arabic). Covers the Unity Localization setup the template uses - project locales, one string table collection per feature, using strings from UXML and C#, fonts - and how to check the result.
---

# Localize the Industry Viewer Template

The template uses the Unity Localization package. Text shown to users is never a literal in UXML or
C#; it comes from a **string table**, so it follows the language the user picks in the in-app
settings.

## How it is organized

- **Locales** (the languages offered): one asset per language in `Assets/Features/Localization/`,
  listed in `Assets/Features/Localization/Localization Settings.asset`.
- **One string table collection per feature or tool**, in that feature's `Localization/` folder, for
  example `Assets/Features/Assets/Localization/Assets.asset` or
  `Assets/Streaming Tool/Measure Tool/Localization/`. A collection is a `<Name> Shared Data.asset`
  (the keys) plus one `<Name>_<locale>.asset` per language (the translations).
- **Addressables:** string tables load at runtime through Addressables. Unity adds new tables to
  `Assets/AddressableAssetsData/AssetGroups/Localization-*.asset` by itself; commit those changes
  with the tables. When building a player, accept **Build with Addressables** so new or changed
  tables are included.
- **Fonts:** `Assets/UI Toolkit/UITK Text Settings.asset` lists fallback fonts (Noto Sans CJK,
  Noto Sans Arabic, ...) in `Assets/Fonts/`. A language whose script none of them covers shows empty
  boxes until you add a font asset for it to the fallback list.
- The language picker is in the in-app settings (`Assets/In App Settings/Scripts/InAppSettings.cs`);
  it lists `LocalizationSettings.AvailableLocales`, so a new locale shows up there by itself.

## Add a language

Mostly Unity Editor work; guide the user through it:

1. Select `Assets/Features/Localization/Localization Settings.asset` and choose **Add Locale**
   (or open **Window > Asset Management > Localization Tables > Locale Generator**).
2. Every string table collection now misses a table for that locale. For each collection (search
   the Project window for `t:StringTableCollection`), select it and, under **Missing Tables**,
   choose **Create**. A collection without a table for the language shows its text in no language.
3. Translate in **Window > Asset Management > Localization Tables**. What an untranslated entry shows
   depends on the locale's fallback and the Localization Settings' missing-translation option, so
   fill every entry rather than relying on it.
4. If the script needs a font that isn't there (see Fonts above), add one.

## Add or change text

1. Pick the string table of the feature that owns the UI (the folder of the UXML or script you're
   editing). Create a new collection only for a new feature or tool.
2. Add a key in **Localization Tables**, with the English text and, ideally, every other locale.
   Prefer descriptive keys (`SaveButton`, `DeleteThreadMessage`); never reuse a key for different
   meanings.
3. Use it:
   - **In UXML**, bind the element's text to the entry, as `Assets/UI/UIMain.uxml` does:
     ```xml
     <Bindings>
         <UnityEngine.Localization.LocalizedString property="text" table="GUID:..." entry="Id(...)" />
     </Bindings>
     ```
     The table GUID and entry ID are easiest to set in UI Builder (right-click the property >
     **Add binding** > Localized String), not by hand.
   - **In C#**, keep `LocalizedString` fields on a ScriptableObject or component set in the
     Inspector (pattern: `Assets/Features/Collaboration/Scripts/LocalizedStringAsset.cs`), and read
     them with `await localizedString.GetLocalizedStringAsync()`. Strings that contain values use
     Smart Strings rather than concatenation, so word order can change per language.
4. Changing an English source text: update the translations or clear them, so other languages don't
   keep the old meaning.

## Check it

Report each as done or not done.

1. No compile errors and no Localization warnings about missing tables or entries in the Console.
2. Play mode: switch the language in the in-app settings and look at every screen you touched, in
   at least English and one other language, including a right-to-left or CJK one if you added fonts.
3. Long translations (German, Finnish, ...) still fit their buttons and labels.
4. A player build was made with Addressables built, if the build is the deliverable.

Last verified against: Industry Viewer Template 2.4.0, Unity 6000.3, Localization 1.5.
