using System;
using System.Collections.Generic;
using System.IO;
using Unity.AppUI.UI;
using System.Linq;
using Unity.Cloud.Collaboration;
using Unity.Industry.Viewer.Shared;
using UnityEngine.UIElements;
using Unity.AppUI.Core;
using System.Text.RegularExpressions;
using UnityEngine;
using Unity.Cloud.Common;
using Unity.Industry.Viewer.Assets;
using Unity.Cloud.Identity;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Unity.Industry.Viewer.Collaboration
{
    public static partial class CollaborationUIUtility
    {
        // The composer highlight layer: a read-only TextElement overlaid on the editable
        // text that renders ALL of the text — plain runs in the captured theme color and
        // mention runs in blue — while the editable element's own ink is made transparent.
        // Every glyph is drawn exactly once (painting blue OVER the editable glyphs left a
        // visible anti-aliasing rim on high-DPI displays). The caret and the selection
        // highlight are drawn by separate painters with their own theme colors, so hiding
        // the ink does not affect them. All inserted rich-text tags are zero-width, so the
        // mirror's line wrapping stays glyph-identical to the editable buffer. Until the
        // theme text color has been captured (first laid-out sync), the editable ink stays
        // visible and the mirror stays empty, so text is never invisible.
        private class MentionMirror
        {
            public TextElement Element;
            public TextElement Source;
            public ScrollView InnerScroll; // The TextField's internal scroller, if any.
            public string TextColorHex; // "#RRGGBBAA"; null until captured.
        }

        private static readonly ConditionalWeakTable<TextArea, MentionMirror> s_MentionMirrors = new();

        public static void AttachMentionMirror(TextArea textArea)
        {
            if (textArea == null) return;
            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            var source = textField?.Q<TextElement>();
            if (source == null || textField.parent == null) return;

            // Idempotent for repeated InitializeUI calls on the same composer.
            if (s_MentionMirrors.TryGetValue(textArea, out var existing) && existing.Element?.parent == textField.parent) return;

            var mirrorElement = new TextElement
            {
                pickingMode = PickingMode.Ignore,
                focusable = false,
                enableRichText = true
            };
            mirrorElement.style.position = Position.Absolute;
            // Base color must stay OPAQUE: UI Toolkit combines it with the per-run rich-text
            // colors, so a transparent base would wipe out the colored runs. White is only a
            // placeholder — the first laid-out sync replaces it with the captured theme
            // color, which the zero-mention fast path in RefreshMentionMirror renders directly.
            mirrorElement.style.color = Color.white;
            // The mirror is aligned to the source's CONTENT rect, so it must not add any
            // box-model offsets of its own (theme rules could give a bare TextElement some).
            mirrorElement.style.marginLeft = 0;
            mirrorElement.style.marginTop = 0;
            mirrorElement.style.marginRight = 0;
            mirrorElement.style.marginBottom = 0;
            mirrorElement.style.paddingLeft = 0;
            mirrorElement.style.paddingTop = 0;
            mirrorElement.style.paddingRight = 0;
            mirrorElement.style.paddingBottom = 0;

            // Re-attach: carry the previously captured theme color over (the editable ink
            // is already transparent, so re-capturing from the source would freeze
            // '#00000000' and render all plain text invisible) and retire the old overlay.
            if (existing?.TextColorHex != null && ColorUtility.TryParseHtmlString(existing.TextColorHex, out var carriedColor))
            {
                mirrorElement.style.color = carriedColor;
            }
            existing?.Element?.RemoveFromHierarchy();

            var innerScroll = textField.Q<ScrollView>();
            s_MentionMirrors.Remove(textArea);
            s_MentionMirrors.Add(textArea, new MentionMirror { Element = mirrorElement, Source = source, InnerScroll = innerScroll, TextColorHex = existing?.TextColorHex });

            // Sibling of the TextField inside the ScrollView content: it scrolls with the
            // text and paints above the input, WITHOUT touching the TextField's internal
            // hierarchy (foreign children inside TextInput interfere with the text engine).
            textField.parent.Add(mirrorElement);
            source.RegisterCallback<GeometryChangedEvent>(_ => SyncMentionMirror(textArea));
            textField.RegisterCallback<GeometryChangedEvent>(_ => SyncMentionMirror(textArea));
            // Unity's multiline TextField scrolls its text via an internal ScrollView whose
            // scrolling does not raise GeometryChangedEvent — track its scrollers too.
            if (innerScroll != null)
            {
                innerScroll.verticalScroller.valueChanged += _ => SyncMentionMirror(textArea);
                innerScroll.horizontalScroller.valueChanged += _ => SyncMentionMirror(textArea);
            }
            SyncMentionMirror(textArea);
            RefreshMentionMirror(textArea, textArea.value);
        }

        private static void SyncMentionMirror(TextArea textArea)
        {
            if (!s_MentionMirrors.TryGetValue(textArea, out var mirror)) return;
            var source = mirror.Source;
            var element = mirror.Element;
            var host = element?.parent;
            if (source == null || element == null || host == null || source.panel == null) return;

            if (mirror.TextColorHex == null && !float.IsNaN(source.layout.width) && source.layout.width > 0
                && source.resolvedStyle.color.a > 0f)
            {
                // First laid-out sync: capture the theme text color for the mirror's plain
                // runs, then hide the editable ink — from here on the mirror is the only
                // visible text layer. The zero-alpha guard keeps already-hidden ink (e.g.
                // after a re-attach) from being frozen as the mirror color.
                mirror.TextColorHex = "#" + ColorUtility.ToHtmlStringRGBA(source.resolvedStyle.color);
                // The mirror's own base becomes the theme color (opaque, so per-run
                // rich-text colors still combine) so plain text can render without markup.
                element.style.color = source.resolvedStyle.color;
                source.style.color = Color.clear;
                RefreshMentionMirror(textArea, textArea.value);
            }

            // Place the mirror over the source's CONTENT rect (the area its glyphs render
            // in) using pure LAYOUT coordinates: walk the layout positions from the source
            // up to the host. Layout values are immune to transforms, which is essential —
            // measuring via worldBound raced transform updates (the keyboard-float
            // translate, world-space XR panels) and permanently parked the mirror off the
            // input. Scrolling inside the field IS transform-based, so it is reapplied
            // explicitly from the inner ScrollView's scrollOffset (a plain property).
            Vector2 targetPos = source.contentRect.position;
            var walker = (VisualElement)source;
            while (walker != null && walker != host)
            {
                targetPos += walker.layout.position;
                walker = walker.hierarchy.parent;
            }
            if (walker == null) return; // Source is no longer under the host.
            if (mirror.InnerScroll != null)
            {
                targetPos -= mirror.InnerScroll.scrollOffset;
            }
            if (float.IsNaN(targetPos.x) || float.IsNaN(targetPos.y)
                || float.IsNaN(source.contentRect.width) || float.IsNaN(source.contentRect.height)) return;

            var style = element.style;
            style.width = source.contentRect.width;
            style.height = source.contentRect.height;
            // Absolute insets are relative to the host's padding box, while the walk
            // produced border-box coordinates — the host's border widths come off.
            style.left = targetPos.x - host.resolvedStyle.borderLeftWidth;
            style.top = targetPos.y - host.resolvedStyle.borderTopWidth;

            // Text shaping must match the editable element exactly so wrap points align.
            var resolved = source.resolvedStyle;
            style.whiteSpace = resolved.whiteSpace;
            style.fontSize = resolved.fontSize;
            style.unityFontStyleAndWeight = resolved.unityFontStyleAndWeight;
            style.letterSpacing = resolved.letterSpacing;
            style.wordSpacing = resolved.wordSpacing;
            style.unityParagraphSpacing = resolved.unityParagraphSpacing;
            style.unityTextAlign = resolved.unityTextAlign;
        }

        private static void RefreshMentionMirror(TextArea textArea, string plainText)
        {
            if (textArea == null) return;
            if (!s_MentionMirrors.TryGetValue(textArea, out var mirror) || mirror.Element == null) return;
            // CRITICAL: never use the .text setter here. TextElement implements
            // INotifyValueChanged<string>, so .text fires a ChangeEvent<string> that bubbles
            // into the TextArea's input handling and gets adopted as the composer VALUE
            // (turning the field into our markup, then into empty). SetValueWithoutNotify
            // updates the rendered text silently.
            string content;
            if (mirror.TextColorHex == null)
            {
                content = string.Empty;
            }
            else
            {
                var tracker = GetTracker(textArea);
                // Fast path for the common case: no mention runs and nothing the rich-text
                // parser could interpret — assign the plain text directly (the mirror's own
                // base color is the captured theme color) instead of rebuilding the full
                // markup on every keystroke.
                content = tracker.Spans.Count == 0 && (plainText == null || plainText.IndexOf('<') < 0)
                    ? plainText ?? string.Empty
                    : BuildMirrorText(plainText, tracker, mirror.TextColorHex);
            }
            ((INotifyValueChanged<string>)mirror.Element).SetValueWithoutNotify(content);
        }

        private static string BuildMirrorText(string plainText, MentionSpanTracker tracker, string baseColorHex)
        {
            if (string.IsNullOrEmpty(plainText)) return string.Empty;

            var spans = tracker.Spans;
            var builder = new StringBuilder(plainText.Length + spans.Count * 32 + 32);
            int cursor = 0;
            foreach (var span in spans)
            {
                if (span.Start < cursor || span.End > plainText.Length) continue;
                AppendSegment(builder, plainText.Substring(cursor, span.Start - cursor), baseColorHex);
                AppendSegment(builder, plainText.Substring(span.Start, span.Length), k_MentionColorHex);
                cursor = span.End;
            }
            AppendSegment(builder, plainText.Substring(cursor), baseColorHex);
            return builder.ToString();

            static void AppendSegment(StringBuilder builder, string segment, string colorHex)
            {
                if (string.IsNullOrEmpty(segment)) return;
                builder.Append("<color=").Append(colorHex).Append('>')
                    .Append(EscapeForRichText(segment))
                    .Append("</color>");
            }
        }

        // Rich text is on for the mirror, so user-typed markup must render literally: wrap
        // segments in <noparse>, splitting any literal "</noparse>" across a close/reopen
        // boundary so it can't terminate the block early.
        private static string EscapeForRichText(string segment)
        {
            return "<noparse>" + segment.Replace("</noparse>", "</</noparse><noparse>noparse>") + "</noparse>";
        }
    }
}
