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
        // Drives the @-mention typeahead over a plain-text composer: keeps the span model in
        // sync with every edit and opens/filters the name-suggestion popover.
        public static void OnTextAreaValueChanging(AssetInfo assetInfo, ChangingEvent<string> evt)
        {
            var textArea = evt.target as TextArea;
            if(textArea == null) return;
            ProcessTextChange(assetInfo, textArea, evt.newValue);
        }

        // Single entry point for composer text changes, fed by both the value-changing events
        // and the focused poll (EnableMentionInputPipeline). The previous text always comes
        // from the tracker's LastObservedText snapshot, so the two sources dedupe naturally.
        // Punctuation that swallows the auto-inserted space when typed directly after a
        // completed mention (Slack behavior): "@Name ," becomes "@Name,". The apostrophe
        // makes possessives read naturally ("@Name's"); the full-width set covers CJK.
        private const string k_AutoSpaceSwallowingPunctuation = ",.!?;:'\")]}、，。！？；：";

        // Slack-style smart punctuation: single-shot, armed by InsertNameTagging and
        // consumed by whatever edit comes next. Only a lone punctuation character typed
        // right after the auto-space rewrites the text; anything else is left alone.
        private static bool TrySwallowAutoSpace(TextArea textArea, MentionSpanTracker tracker, string previousText, string newText)
        {
            if (!s_InputBindings.TryGetValue(textArea, out var binding)) return false;
            int spaceIndex = binding.PendingAutoSpace;
            if (spaceIndex < 0) return false;
            binding.PendingAutoSpace = -1;

            if (newText.Length != previousText.Length + 1) return false;
            int insertPos = tracker.LastEditEnd - 1;
            if (insertPos != spaceIndex + 1) return false;
            if (spaceIndex >= previousText.Length || previousText[spaceIndex] != ' ') return false;
            if (k_AutoSpaceSwallowingPunctuation.IndexOf(newText[insertPos]) < 0) return false;
            // Never fuse the punctuation onto a following word: mid-text, the auto-space
            // may be the only separator before pre-existing text.
            if (insertPos + 1 < newText.Length && !char.IsWhiteSpace(newText[insertPos + 1])) return false;

            // Drop the auto-space so the punctuation sits tight after the mention. The
            // mention span ends exactly where the space was, so it survives the removal.
            var corrected = newText.Remove(spaceIndex, 1);
            tracker.ApplyTextChange(newText, corrected);
            CommitProgrammaticText(textArea, tracker, corrected);

            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            if (textField != null)
            {
                int caret = spaceIndex + 1; // Right after the punctuation.
                textField.cursorIndex = caret;
                textField.selectIndex = caret;
                SchedulePostInsertCaret(textArea, textField, corrected, caret);
            }
            return true;
        }

        private static void ProcessTextChange(AssetInfo? assetInfo, TextArea textArea, string newValue)
        {
            var tracker = GetTracker(textArea);
            string previousText = tracker.LastObservedText ?? string.Empty;
            string newText = newValue ?? string.Empty;
            if (string.Equals(previousText, newText, StringComparison.Ordinal)) return;
            tracker.LastObservedText = newText;

            // Shift spans past the edit; dissolve any span the edit touched.
            tracker.ApplyTextChange(previousText, newText);

            if (TrySwallowAutoSpace(textArea, tracker, previousText, newText)) return;

            RefreshMentionMirror(textArea, newText);

            // Everything below is the typeahead, which needs the asset's organization;
            // the text/span/mirror upkeep above must run even while the selected asset
            // is transiently unavailable.
            if (!assetInfo.HasValue) return;
            OrganizationId organizationId = assetInfo.Value.Asset.Descriptor.OrganizationId;

            if (string.IsNullOrEmpty(newText))
            {
                if (ReferenceEquals(s_ActiveTypeaheadComposer, textArea))
                {
                    NamePopover?.Dismiss();
                }
                return;
            }

            // The popover-open branch only applies to the composer that OWNS the popover:
            // another composer's edits must not filter, dismiss, or rebind it with their
            // own (possibly stale) '@' anchor.
            if (NamePopover != null && ReferenceEquals(s_ActiveTypeaheadComposer, textArea))
            {
                // Popover already open: refresh the filter from the text between the '@' anchor
                // and the position of the edit that just happened.
                int anchorIndex = 0;
                if (textArea.userData is (int idx, string _))
                    anchorIndex = idx;

                int editEnd = tracker.LastEditEnd;
                if (anchorIndex <= 0 || anchorIndex > newText.Length
                    || newText[anchorIndex - 1] != '@' || editEnd < anchorIndex)
                {
                    // The triggering '@' is gone or the edit moved before it.
                    NamePopover.Dismiss();
                    return;
                }

                string searchName = newText.Substring(anchorIndex, editEnd - anchorIndex);
                int breakIndex = searchName.IndexOfAny(new[] { '\n', '\r' });
                if (breakIndex >= 0)
                {
                    // A single newline typed at the end of the filter while the list is open
                    // is Enter on a platform where hardware-key events never reach UI Toolkit
                    // (e.g. an iPad keyboard cover — iOS's native text input consumes them):
                    // treat it as confirming the highlighted suggestion. On desktop the
                    // KeyDown handler intercepts Enter before it can insert a newline, so
                    // this path and that one are mutually exclusive.
                    bool isSingleCharInsert = newText.Length == previousText.Length + 1;
                    bool breakAtEnd = breakIndex == searchName.Length - 1;
                    bool hasSelection = TryGetSelectedSuggestion(out var suggestion);
                    if (isSingleCharInsert && breakAtEnd && hasSelection)
                    {
                        var cleanedText = newText.Remove(anchorIndex + breakIndex, 1);
                        tracker.ApplyTextChange(newText, cleanedText);
                        CommitProgrammaticText(textArea, tracker, cleanedText);
                        textArea.userData = (anchorIndex, searchName.Substring(0, breakIndex));
                        NamePopover.Dismiss();
                        suggestion.Click();
                        return;
                    }
                    NamePopover.Dismiss();
                    return;
                }
                textArea.userData = (anchorIndex, searchName);

                var suggestedNames = ReturnSuggestedNames(organizationId, searchName);
                if (suggestedNames == null || suggestedNames.Count == 0)
                {
                    NamePopover.Dismiss();
                    return;
                }

                VisualElement parent = null;
                foreach (var nameButton in NamePopover.containerView.Query<NameSuggestionButton>().ToList())
                {
                    parent ??= nameButton.parent;
                    nameButton.RemoveFromHierarchy();
                }
                MakeNameSuggestionButton(textArea, NamePopover, parent, suggestedNames);
                return;
            }

            // A completed tag was just dissolved by this edit (e.g. backspacing into it):
            // Slack behavior — the tag un-pills and the suggestion list re-opens, querying
            // whatever is left between its '@' and the edit position. Only while the user
            // is actually editing: dissolves can also arrive from background text syncs
            // (e.g. a platform keyboard session tearing down), and those must not pop UI
            // on an unfocused composer.
            var dissolved = tracker.LastDissolvedSpan;
            if (dissolved != null && dissolved.Start < newText.Length && newText[dissolved.Start] == '@'
                && (!s_InputBindings.TryGetValue(textArea, out var dissolveBinding) || dissolveBinding.HasFocus))
            {
                int anchor = dissolved.Start + 1;
                int dissolvedEditEnd = tracker.LastEditEnd;
                if (dissolvedEditEnd >= anchor)
                {
                    string search = newText.Substring(anchor, dissolvedEditEnd - anchor);
                    if (search.IndexOf('\n') < 0)
                    {
                        if (m_OrganizationMembers == null || !m_OrganizationMembers.ContainsKey(organizationId))
                        {
                            _ = GetMemberAndSuggestNames(organizationId, anchor, textArea, search);
                        }
                        else
                        {
                            ShowNameSuggestion(organizationId, anchor, textArea, search);
                        }
                    }
                }
                return;
            }

            // Check if a single "@" was just inserted. The tracker's diff already located
            // the edit (LastEditEnd = position right after it) — reusing it keeps the
            // popover anchor and the span shifts agreeing on ambiguous inserts.
            if (newText.Length == previousText.Length + 1)
            {
                int diffIndex = tracker.LastEditEnd - 1;
                if (diffIndex >= 0 && diffIndex < newText.Length && newText[diffIndex] == '@')
                {
                    int startIndex = diffIndex + 1;
                    if (m_OrganizationMembers == null || !m_OrganizationMembers.ContainsKey(organizationId))
                    {
                        _ = GetMemberAndSuggestNames(organizationId, startIndex, textArea, string.Empty);
                    }
                    else
                    {
                        ShowNameSuggestion(organizationId, startIndex, textArea, string.Empty);
                    }
                }
            }
            return;

            async Task GetMemberAndSuggestNames(OrganizationId organizationId, int startIndex, TextArea ta, string initialSearch)
            {
                await GetOrgMembers(organizationId);
                ShowNameSuggestion(organizationId, startIndex, ta, initialSearch);
            }

        }

        private static void ShowNameSuggestion(OrganizationId organizationId, int startIndex, TextArea textArea, string initialSearch)
        {
            if (NamePopover != null)
            {
                // Single-popover model: an open list belonging to THIS composer means
                // nothing to do; one left open on ANOTHER composer is taken over (its
                // late dismissed callback tears down only its own composer's handlers).
                if (ReferenceEquals(s_ActiveTypeaheadComposer, textArea)) return;
                NamePopover.Dismiss();
                NamePopover = null;
            }

            var suggestedNames = ReturnSuggestedNames(organizationId, initialSearch);

            if(suggestedNames == null || suggestedNames.Count == 0) return;

            VisualElement nameSuggestionMenu = new VisualElement();

            nameSuggestionMenu.AddToClassList("thread-Popover-menu");
            textArea.userData = (startIndex, initialSearch);
            s_ActiveTypeaheadComposer = textArea;
            // Beside the composer on flat screens; ABOVE it (Slack-style) on headsets —
            // the world-space VR panels (notably the streaming scene's) have no side
            // room, which pushed a Start-placed popover away from the field entirely.
            // A bottom-docked composer always has the comment list's headroom above it.
            var placement = UsesXRSystemKeyboard
                ? PopoverPlacement.TopStart
                : PopoverPlacement.Start;
            NamePopover = Popover.Build(textArea, nameSuggestionMenu).SetArrowVisible(false)
                .SetPlacement(placement);

            MakeNameSuggestionButton(textArea, NamePopover, nameSuggestionMenu, suggestedNames);

            NamePopover.Show();

            NamePopover.shown += PopoverMenuOnShown;
            NamePopover.dismissed += NamePopoverOnDismissed;
            return;

            void PopoverMenuOnShown(Popover obj)
            {
                obj.shown -= PopoverMenuOnShown;
                textArea.RegisterCallback<KeyDownEvent>(OnKeyDownWithPopover, TrickleDown.TrickleDown);
                // On touch platforms hardware-keyboard events never reach UI Toolkit
                // (consumed by the native text input), so navigation is polled instead.
                if (Application.isMobilePlatform && s_InputBindings.TryGetValue(textArea, out var binding))
                {
                    // Seed the transition detectors so opening the popover doesn't count
                    // as a keyboard change (or a commit), and drain arrow presses latched
                    // while no popover was open so they can't pre-move the selection.
                    s_HadHardwareKeyboardAtLastPoll = MentionHardwareKeys.HasHardwareKeyboard;
                    MentionHardwareKeys.ConsumeUpPressed();
                    MentionHardwareKeys.ConsumeDownPressed();
                    s_LastNavKeyboardStatus = textArea.Q<UnityEngine.UIElements.TextField>()?.touchScreenKeyboard?.status
                        ?? TouchScreenKeyboard.Status.Canceled;
                    binding.NavPoller ??= textArea.schedule.Execute(() => PollHardwareNavigation(textArea)).Every(1);
                    binding.NavPoller.Resume();
                }
                textArea.Focus();
            }

            void NamePopoverOnDismissed(Popover popover, DismissType arg2)
            {
                popover.dismissed -= NamePopoverOnDismissed;
                // A dismissal callback can arrive late (dismissals are animated/async),
                // after a NEWER popover has already opened. The shared per-composer
                // handlers (the KeyDown registration and the nav poll) may only be torn
                // down when no live popover still relies on them: either this callback
                // belongs to the current popover, or the current popover lives on a
                // DIFFERENT composer (whose handlers are its own).
                bool isCurrent = ReferenceEquals(NamePopover, popover);
                if (isCurrent || !ReferenceEquals(s_ActiveTypeaheadComposer, textArea))
                {
                    textArea.UnregisterCallback<KeyDownEvent>(OnKeyDownWithPopover, TrickleDown.TrickleDown);
                    if (s_InputBindings.TryGetValue(textArea, out var binding))
                    {
                        binding.NavPoller?.Pause();
                    }
                }
                if (!isCurrent) return;
                JustDismissedPopover = true;
                Object.FindAnyObjectByType<CollaborationUIBase>()?.ResetDismissedPopover();
                NamePopover = null;
            }
        }

        private static void OnKeyDownWithPopover(KeyDownEvent keydownEvt)
        {
            if (NamePopover == null) return;
            if (keydownEvt.keyCode is KeyCode.UpArrow or KeyCode.DownArrow)
            {
                keydownEvt.StopPropagation();
                MoveNameSuggestionSelection(keydownEvt.keyCode == KeyCode.UpArrow ? -1 : +1);
                return;
            }

            if (keydownEvt.keyCode == KeyCode.Return || keydownEvt.keyCode == KeyCode.KeypadEnter)
            {
                keydownEvt.StopPropagation();
                shouldIgnoreKey = true;
                return;
            }

            if (shouldIgnoreKey && keydownEvt.keyCode == KeyCode.None)
            {
                keydownEvt.StopPropagation();
                if (!TryGetSelectedSuggestion(out var controller)) return;
                NamePopover?.Dismiss();
                controller.Click();
            }
            shouldIgnoreKey = false;
        }
    }
}
