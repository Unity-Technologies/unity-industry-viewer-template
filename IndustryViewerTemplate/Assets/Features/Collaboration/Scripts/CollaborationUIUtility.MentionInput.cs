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
        // How often a focused composer is polled for text changes the value-changing events
        // may have missed (on-screen keyboards can commit text in batches).
        private const long k_MentionPollIntervalMs = 150;

        private class MentionInputBinding
        {
            public IVisualElementScheduledItem Poller;
            public IVisualElementScheduledItem NavPoller;
            public IVisualElementScheduledItem TypeaheadRecovery;
            public IVisualElementScheduledItem PendingCommit;
            public Func<AssetInfo?> AssetInfoProvider;
            public UnityEngine.UIElements.TextField TextField; // Inner field, resolved once.
            public bool HasFocus;
            public float KeyboardOffset;
            // Index of the space auto-inserted by the last mention completion; -1 when
            // none is pending. Armed by InsertNameTagging, consumed by the next edit.
            public int PendingAutoSpace = -1;
        }

        // The composer that most recently ran the typeahead; used to recover it after a
        // keyboard device transition. Cleared when that composer's mentions are cleared.
        private static TextArea s_ActiveTypeaheadComposer;

        /// <summary>
        /// On Android, connecting or disconnecting an input device (e.g. a Bluetooth
        /// keyboard) restarts the platform input pipeline, which blurs the focused field
        /// and dismisses the suggestion popover mid-typeahead. This retries for a couple
        /// of seconds: restore focus first, then re-open the popover with the filter it
        /// had — everything needed (the '@' anchor and the typed filter) is still in the
        /// composer's userData, validated against the current text before reopening.
        /// </summary>
        private static void ScheduleTypeaheadRecovery(TextArea textArea)
        {
            if (!ReferenceEquals(s_ActiveTypeaheadComposer, textArea)) return;
            if (!s_InputBindings.TryGetValue(textArea, out var binding)) return;

            binding.TypeaheadRecovery?.Pause();
            int attemptsLeft = 30; // ~5s at 166ms — BT handshake + input restart settle asynchronously.
            IVisualElementScheduledItem recovery = null;
            recovery = textArea.schedule.Execute(() =>
            {
                attemptsLeft--;
                if (attemptsLeft <= 0 || TryRecoverTypeahead(textArea, binding))
                {
                    recovery.Pause();
                }
            }).Every(166);
            binding.TypeaheadRecovery = recovery;
        }

        // Returns true when recovery is finished (popover alive again) or no longer
        // applicable (the pending '@' filter is gone, completed, or was never valid).
        private static bool TryRecoverTypeahead(TextArea textArea, MentionInputBinding binding)
        {
            if (!ReferenceEquals(s_ActiveTypeaheadComposer, textArea)) return true;
            if (textArea.userData is not (int anchorIndex, string searchName)) return true;

            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            var value = textField?.value ?? string.Empty;
            searchName ??= string.Empty;
            if (anchorIndex <= 0 || anchorIndex > value.Length || value[anchorIndex - 1] != '@') return true;
            if (anchorIndex + searchName.Length > value.Length) return true;
            if (!string.Equals(value.Substring(anchorIndex, searchName.Length), searchName, StringComparison.Ordinal)) return true;

            var spans = GetTracker(textArea).Spans;
            for (int i = 0; i < spans.Count; i++)
            {
                if (spans[i].Start == anchorIndex - 1) return true; // Already completed into a mention.
            }

            // The teardown (blur + popover dismissal) lands hundreds of milliseconds
            // AFTER the device-change event, so "everything still healthy" means keep
            // watching until the window expires — not that there is nothing to fix.
            if (NamePopover != null)
            {
                if (binding.HasFocus) return false;
                // Popover survived but the composer lost focus: take focus back.
                textArea.Focus();
                return false;
            }

            if (!binding.HasFocus)
            {
                textArea.Focus();
                return false; // Let focus settle before reopening the popover.
            }

            var assetInfo = binding.AssetInfoProvider?.Invoke();
            if (assetInfo == null || !assetInfo.HasValue) return false;
            ShowNameSuggestion(assetInfo.Value.Asset.Descriptor.OrganizationId, anchorIndex, textArea, searchName);
            return NamePopover != null;
        }

        // Gap kept between the composer's bottom edge and the on-screen keyboard.
        private const float k_KeyboardClearanceMargin = 8f;

        // Floats the focused composer up just enough to clear the on-screen keyboard (and
        // back once it hides). With the OS input companion field hidden (hideMobileInput),
        // the composer is the only place the user can see what they type, so it must not
        // sit underneath the keyboard. Only the keyboard's HEIGHT is used — its rect origin
        // conventions vary by platform, but it always docks to the bottom edge. The mention
        // mirror is a child of the TextArea, so it follows the translation automatically.
        private static void AdjustComposerForKeyboard(TextArea textArea, MentionInputBinding binding)
        {
            float target = 0f;
            if (textArea.panel != null)
            {
                float keyboardHeight = SoftKeyboardMetrics.GetHeightPixels();
                if (keyboardHeight > 0f)
                {
                    float keyboardTopPanelY = RuntimePanelUtils.ScreenToPanel(textArea.panel,
                        new Vector2(0f, Screen.height - keyboardHeight)).y;
                    // worldBound already includes the current translation; add it back to
                    // measure from the composer's resting position.
                    float restingBottom = textArea.worldBound.yMax + binding.KeyboardOffset;
                    float overlap = restingBottom + k_KeyboardClearanceMargin - keyboardTopPanelY;
                    if (overlap > 0f)
                    {
                        target = overlap;
                    }
                }
            }

            if (!Mathf.Approximately(target, binding.KeyboardOffset))
            {
                binding.KeyboardOffset = target;
                textArea.style.translate = new Translate(0f, -target);
            }
        }

        private static readonly ConditionalWeakTable<TextArea, MentionInputBinding> s_InputBindings = new();

        /// <summary>
        /// Completes a composer's mention input pipeline so it works with every input source:
        /// a focused-only poll feeds the same change processing as the value-changing events
        /// (deduped via the tracker's LastObservedText snapshot), catching on-screen-keyboard
        /// commits that never fire per-keystroke events. It also watches input device changes
        /// — WITHOUT blurring the field — so a hardware keyboard (e.g. an iPad keyboard
        /// cover) can attach or detach mid-edit while text, spans, highlight, and the
        /// typeahead caret survive untouched.
        /// </summary>
        /// <summary>
        /// One-stop mention support for a composer: hides the OS companion input bar,
        /// forces the buffer to plain text, attaches the highlight mirror, and enables
        /// the input pipeline. BOTH mention composers (the reply box and the annotation
        /// edit box) must initialize through here so their behavior can never diverge.
        /// </summary>
        public static void SetupMentionComposer(TextArea textArea, Func<AssetInfo?> assetInfoProvider)
        {
            var textField = textArea?.Q<UnityEngine.UIElements.TextField>();
            if (textField == null) return;
            // Always hide the OS input companion field: the composer itself is the text
            // view, and the native bar (with its own accept/cancel buttons) duplicates it.
            // The old "Keyboard.current == null" heuristic is unreliable — iOS always
            // reports a keyboard device even without one attached.
            textField.hideMobileInput = true;
            // The composer buffer is always plain text (mentions live in MentionSpanTracker,
            // not as markup in the field), so rich text stays off regardless of input device.
            textField.Q<TextElement>().enableRichText = false;
            // The highlight overlay that renders confirmed mentions in color.
            AttachMentionMirror(textArea);
            // Poll + device-change handling so mentions work with on-screen keyboards and
            // survive a hardware keyboard attaching/detaching mid-edit.
            EnableMentionInputPipeline(textArea, assetInfoProvider);
        }

        public static void EnableMentionInputPipeline(TextArea textArea, Func<AssetInfo?> assetInfoProvider)
        {
            if (textArea == null || assetInfoProvider == null) return;
            if (s_InputBindings.TryGetValue(textArea, out _)) return; // Once per composer.

            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            if (textField == null) return;

            // A composer is a chat box, not a form field: focusing it must never select
            // the whole message — with everything selected, the first keystroke of a new
            // touch-keyboard session REPLACES the entire text (seen on Quest when
            // refocusing after an Enter-committed mention). The caret instead stays
            // where it was left (e.g. right after an inserted mention).
            textField.textSelection.selectAllOnFocus = false;
            textField.textSelection.selectAllOnMouseUp = false;

            var binding = new MentionInputBinding { AssetInfoProvider = assetInfoProvider, TextField = textField };
            s_InputBindings.Add(textArea, binding);

            // iOS: hardware keys are invisible to Unity, so a tiny native plugin observes
            // them for the popover navigation. Inert stub everywhere else, idempotent here.
            MentionHardwareKeys.Initialize();

            // Poll the INNER field: it always reflects the real buffer, whereas the TextArea's
            // cached value only syncs on change events (which is exactly what can be missing).
            binding.Poller = textArea.schedule.Execute(() =>
            {
                AdjustComposerForKeyboard(textArea, binding);
                // Text/span/mirror upkeep must run even while the selected asset is
                // transiently unavailable (the editable ink is transparent — a stale
                // mirror would be the only visible text); only the typeahead itself
                // needs the asset, gated inside ProcessTextChange.
                ProcessTextChange(assetInfoProvider(), textArea, textField.value);
            }).Every(k_MentionPollIntervalMs);
            binding.Poller.Pause();

            textArea.RegisterCallback<FocusInEvent>(_ =>
            {
                binding.HasFocus = true;
                binding.Poller?.Resume();
            });
            textArea.RegisterCallback<FocusOutEvent>(_ =>
            {
                binding.HasFocus = false;
                binding.Poller?.Pause();
                if (binding.KeyboardOffset != 0f)
                {
                    binding.KeyboardOffset = 0f;
                    textArea.style.translate = new Translate(0f, 0f);
                }
            });

            // Opening the suggestion popover grabs focus (App UI focuses its root element),
            // which blurs the composer for an instant before PopoverMenuOnShown hands focus
            // straight back. On Android that instant closes and re-opens the soft keyboard —
            // a visible blink. When the blur's only cause is our own popover, swallow the
            // event before the text input reacts, so the keyboard session never closes.
            // Mobile-only: desktop has no visible symptom and keeps stock focus behavior.
            if (Application.isMobilePlatform)
            {
                textArea.RegisterCallback<FocusOutEvent>(evt =>
                {
                    if (NamePopover != null && ReferenceEquals(evt.relatedTarget, NamePopover.GetMovableElement()))
                    {
                        evt.StopImmediatePropagation();
                    }
                }, TrickleDown.TrickleDown);
            }

            // Subscribe only while attached: an eager subscription on this process-lifetime
            // static event would pin the composer's whole subtree (one closure per annotation
            // entry), and a composer that never gets attached would leak its handler forever.
            if (textArea.panel != null)
            {
                InputSystem.onDeviceChange += OnDeviceChange;
            }
            textArea.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                InputSystem.onDeviceChange += OnDeviceChange;
            });
            textArea.RegisterCallback<DetachFromPanelEvent>(_ => InputSystem.onDeviceChange -= OnDeviceChange);
            return;

            void OnDeviceChange(InputDevice device, InputDeviceChange change)
            {
                // Bluetooth devices are kept alive across sessions by the Input System:
                // only the FIRST attach is Added — later cycles report Disconnected /
                // Reconnected, so those must trigger the recovery too.
                if (change != InputDeviceChange.Added && change != InputDeviceChange.Removed
                    && change != InputDeviceChange.Disconnected && change != InputDeviceChange.Reconnected) return;
                // Only when this composer's typeahead is OPEN at event time: the teardown
                // being recovered from always arrives after the event, whereas an
                // abandoned '@' from minutes ago must not steal focus and resurrect the
                // popover whenever some unrelated device connects or disconnects.
                if (NamePopover == null || !ReferenceEquals(s_ActiveTypeaheadComposer, textArea)) return;
                // A hardware keyboard attaching/detaching mid-typeahead recreates the platform
                // keyboard session, which can re-seat its caret arbitrarily (seen on iPad: the
                // caret lands right after the '@'). Re-assert the filter-end caret while the
                // new session settles; the popover nav poll performs the restores.
                s_CaretRestoreUntilTime = Time.realtimeSinceStartupAsDouble + k_DeviceChangeCaretRestoreSeconds;
                // On Android the same transition also blurs the field and dismisses the
                // popover; bring both back. NOT on XR headsets: opening/closing the system
                // keyboard overlay is itself a device change there, so recovery would
                // refocus the composer and summon the keyboard right back whenever the
                // user tries to close it.
                if (!UsesXRSystemKeyboard)
                {
                    ScheduleTypeaheadRecovery(textArea);
                }
            }
        }

        // Moves the highlighted row in the open suggestion popover (direction -1 = up, +1 =
        // down, wrapping). Shared by the desktop KeyDown path and the mobile Input System poll.
        private static void MoveNameSuggestionSelection(int direction)
        {
            if (NamePopover == null) return;
            var buttons = NamePopover.containerView.Query<ActionButton>().ToList();
            if (buttons.Count == 0) return;
            int currentIndex = -1;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].selected)
                {
                    currentIndex = i;
                    break;
                }
            }

            currentIndex = direction < 0
                ? (currentIndex <= 0 ? buttons.Count - 1 : currentIndex - 1)
                : (currentIndex >= buttons.Count - 1 ? 0 : currentIndex + 1);

            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].selected = i == currentIndex;
            }
        }

        private static bool TryGetSelectedSuggestion(out UserTaggingButtonController controller)
        {
            controller = null;
            if (NamePopover == null) return false;
            var selectedButton = NamePopover.containerView.Query<ActionButton>()
                .Where(b => b.selected).First();
            controller = selectedButton?.userData as UserTaggingButtonController;
            return controller != null;
        }

        // Drives list navigation from the Input System while the popover is open on touch
        // platforms, where hardware-keyboard key events (e.g. an iPad keyboard cover) are
        // consumed by the native text input and never reach UI Toolkit. Runs every panel
        // update so wasPressedThisFrame is never missed.
        // How many poll ticks to keep re-asserting the caret after an arrow press. The
        // native key handling can move the platform caret after our first restore runs,
        // so a second tick wins that ordering race.
        private static int s_CaretRestoreTicks;

        // Restore window after a keyboard device change: recreating the platform keyboard
        // session (e.g. detaching an iPad keyboard cover mid-typeahead) takes several
        // hundred milliseconds — occasionally over a second — before the new session
        // seats its caret. WALL-CLOCK, not poll ticks: the nav poll runs once per panel
        // update, so a tick count halves on a 120Hz iPad (a 60-tick "second" became
        // ~0.5s there, and slow session settles escaped the window — the caret then
        // stuck wherever the new session put it, e.g. the start of the message).
        private const float k_DeviceChangeCaretRestoreSeconds = 2f;
        private static double s_CaretRestoreUntilTime;

        // Hardware-keyboard presence as seen by the native plugin at the previous nav-poll
        // tick. iOS never reports cover attach/detach through the Input System (its keyboard
        // device is permanent), so transitions are detected from GCKeyboard instead.
        private static bool s_HadHardwareKeyboardAtLastPoll;

        // Session status at the previous nav-poll tick; seeded when the popover opens.
        private static TouchScreenKeyboard.Status s_LastNavKeyboardStatus = TouchScreenKeyboard.Status.Canceled;

        // Quest-verified system-keyboard semantics: Enter ends the session with Status.Done
        // (no key events, no newline), the keyboard overlay is modal (captures the
        // controller rays), and opening/closing it storms onDeviceChange. Other XR
        // runtimes are ASSUMED to behave the same until verified on hardware — when a
        // second headset target lands (e.g. Android XR glasses), audit every use of this
        // predicate and split per-runtime if its keyboard reports Done for a plain
        // dismissal.
        private static bool UsesXRSystemKeyboard => UnityEngine.XR.XRSettings.isDeviceActive;

        // Quest's system keyboard commits with a session-status change instead of key
        // events or a newline: pressing Enter reports Status.Done and closes the keyboard
        // (nothing reaches UI Toolkit). Treat the Visible -> Done transition while the
        // popover is open as confirming the highlighted suggestion. XR-only: on phones
        // and tablets Enter already arrives as a newline in the text, and Done there
        // means the user merely dismissed the keyboard.
        private static bool PollKeyboardCommit(TextArea textArea, MentionInputBinding binding)
        {
            if (!UsesXRSystemKeyboard) return false;
            var textField = binding.TextField;
            var session = textField?.touchScreenKeyboard;
            if (session == null) return false;

            var status = session.status;
            var previous = s_LastNavKeyboardStatus;
            s_LastNavKeyboardStatus = status;
            if (status != TouchScreenKeyboard.Status.Done || previous != TouchScreenKeyboard.Status.Visible) return false;
            if (!TryGetSelectedSuggestion(out var controller)) return false;

            NamePopover?.Dismiss();
            ScheduleDeferredCommit(textArea, binding, textField, controller.UserInfo);
            return true;
        }

        // How long the deferred commit may wait for the dead session's teardown before
        // inserting anyway (the blur normally lands within ~200ms of Done).
        private const int k_DeferredCommitMaxTicks = 12;

        // The insert must WAIT OUT the session teardown: between Done and the blur, UI
        // Toolkit still syncs the field FROM the dead session's text, which would
        // overwrite an immediately-inserted mention with the pre-insert text (seen on
        // Quest as a flash of blue reverting to "@Der"). Rather than a fixed delay, the
        // insert is keyed to the observable end of the teardown — session inactive AND
        // composer blurred — with a capped fallback, and abandons itself if the composer
        // is edited, reset (ClearMentions pauses it), or detached while waiting.
        // The UserInfo is captured up front: the dismissal detaches the popover's buttons,
        // whose Dispose() drops the button controller's state.
        private static void ScheduleDeferredCommit(TextArea textArea, MentionInputBinding binding, UnityEngine.UIElements.TextField textField, IUserInfo userInfo)
        {
            binding.PendingCommit?.Pause();
            var pendingText = textField.value;
            int attemptsLeft = k_DeferredCommitMaxTicks;
            IVisualElementScheduledItem commit = null;
            commit = textArea.schedule.Execute(() =>
            {
                attemptsLeft--;
                if (textArea.panel == null || !string.Equals(textField.value, pendingText, StringComparison.Ordinal))
                {
                    commit.Pause();
                    return;
                }
                var session = textField.touchScreenKeyboard;
                bool teardownDone = !binding.HasFocus && (session == null || !session.active);
                if (!teardownDone && attemptsLeft > 0) return;
                commit.Pause();

                InsertNameTagging(userInfo, textArea);
                // Keep the composing flow going: refocus summons a fresh keyboard
                // session so typing can continue right after the inserted mention
                // (select-all-on-focus is disabled, so nothing gets overwritten). The
                // new session takes a few hundred ms to come up and reseats its caret,
                // so the caret assertion is re-armed with a window long enough to
                // cover it. Closing the keyboard still works — the XR recovery gate
                // keeps it from being resurrected.
                textArea.Focus();
                SchedulePostInsertCaret(textArea, textField, textField.value, textField.cursorIndex, k_RefocusCaretTicks);
            }).Every(50);
            binding.PendingCommit = commit;
        }

        private static void PollHardwareNavigation(TextArea textArea)
        {
            if (NamePopover == null) return;
            if (!s_InputBindings.TryGetValue(textArea, out var binding)) return;
            if (PollKeyboardCommit(textArea, binding)) return;

            bool up = false;
            bool down = false;
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                up = keyboard.upArrowKey.wasPressedThisFrame;
                down = keyboard.downArrowKey.wasPressedThisFrame;
            }
            // iOS surfaces hardware keys only through the native plugin; consume both
            // flags every tick so neither goes stale.
            up |= MentionHardwareKeys.ConsumeUpPressed();
            down |= MentionHardwareKeys.ConsumeDownPressed();

            // A cover attach/detach while the typeahead is open recreates the platform
            // keyboard session, which re-seats its caret arbitrarily (seen on iPad: the
            // caret lands right after the '@'). Only GCKeyboard sees the transition on
            // iOS, so detect it here and re-assert the filter-end caret while the new
            // session settles.
            bool hasHardwareKeyboard = MentionHardwareKeys.HasHardwareKeyboard;
            if (hasHardwareKeyboard != s_HadHardwareKeyboardAtLastPoll)
            {
                s_HadHardwareKeyboardAtLastPoll = hasHardwareKeyboard;
                s_CaretRestoreUntilTime = Time.realtimeSinceStartupAsDouble + k_DeviceChangeCaretRestoreSeconds;
            }

            if (up)
            {
                MoveNameSuggestionSelection(-1);
                s_CaretRestoreTicks = 2;
            }
            else if (down)
            {
                MoveNameSuggestionSelection(+1);
                s_CaretRestoreTicks = 2;
            }

            if (s_CaretRestoreTicks > 0 || Time.realtimeSinceStartupAsDouble < s_CaretRestoreUntilTime)
            {
                if (s_CaretRestoreTicks > 0)
                {
                    s_CaretRestoreTicks--;
                }
                RestoreTypeaheadCaret(textArea, binding.TextField);
            }
        }

        // The key observation is non-consuming, so the platform text session ALSO handles
        // the arrow and moves its caret (on iOS, up = jump to the start of the text —
        // continued typing would land there). Put the caret back at the end of the
        // typeahead filter.
        private static void RestoreTypeaheadCaret(TextArea textArea, UnityEngine.UIElements.TextField textField)
        {
            if (textArea?.userData is not (int anchorIndex, string searchName)) return;
            if (textField == null) return;

            int caret = Mathf.Min(anchorIndex + (searchName?.Length ?? 0), textField.value?.Length ?? 0);
            SetComposerCaret(textField, caret);
        }

        // Sets the composer caret in both layers: UI Toolkit's cursor AND the platform
        // keyboard session's selection — on mobile the session is the source of truth
        // (the field re-syncs from it every frame), so its selection must be set too,
        // not just the UI Toolkit cursor. Only while the session is alive: driving the
        // selection of a torn-down session (e.g. right after Quest's keyboard closed on
        // Enter) can crash the platform keyboard layer.
        private static void SetComposerCaret(UnityEngine.UIElements.TextField textField, int caret)
        {
            textField.cursorIndex = caret;
            textField.selectIndex = caret;
            var nativeKeyboard = textField.touchScreenKeyboard;
            if (nativeKeyboard != null && nativeKeyboard.active)
            {
                nativeKeyboard.selection = new RangeInt(caret, 0);
            }
        }

        private static void MakeNameSuggestionButton(TextArea textArea, Popover popover, VisualElement parent, List<IUserInfo> suggestedNames)
        {
            bool first = true;
            foreach (var userDataKeyName in suggestedNames)
            {
                var nameButton = new NameSuggestionButton
                {
                    selected = first
                };
                first = false;
                var newUserButton = new UserTaggingButtonController(
                    userDataKeyName, 
                    nameButton, textArea, ref popover);
                nameButton.userData = newUserButton;
                
                parent.Add(nameButton);
            }
        }

        public static void InsertNameTagging(IUserInfo userInfo, TextArea textArea)
        {
            // Callable from deferred/scheduled paths: throwing inside a UI Toolkit
            // callback breaks the panel's dispatch loop (freezes ALL UI), so bail
            // instead of dereferencing anything that may have been torn down.
            if (userInfo == null || textArea == null) return;
            var anchorIndex = 0;
            string searchValue = string.Empty;
            if (textArea.userData is (int i, string s))
            {
                anchorIndex = i;
                searchValue = s;
            }
            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            var currentValue = textField.value;

            // The anchor points right after the '@' that opened the popover; bail if it's
            // gone, and only replace text that actually IS "@" + the recorded filter —
            // userData can lag the buffer (async member fetch racing typing, edits landing
            // inside the poll window), and removing anything else corrupts the message.
            searchValue ??= string.Empty;
            if (anchorIndex <= 0 || anchorIndex > currentValue.Length || currentValue[anchorIndex - 1] != '@') return;
            if (anchorIndex + searchValue.Length > currentValue.Length
                || !string.Equals(currentValue.Substring(anchorIndex, searchValue.Length), searchValue, StringComparison.Ordinal)) return;

            // Replace the '@' + typed partial name with the visible mention text (plain, no
            // markup) followed by a space so subsequent typing lands outside the span.
            int atIndex = anchorIndex - 1;
            int removeLength = 1 + searchValue.Length;
            var safeName = SanitizeMentionName(userInfo.Name);
            var visibleTag = "@" + safeName;
            var newText = currentValue.Remove(atIndex, removeLength).Insert(atIndex, visibleTag + " ");

            // Run the replacement through the tracker (shifts existing spans), register the
            // new span, then commit buffer + snapshot + mirror together.
            var tracker = GetTracker(textArea);
            tracker.ApplyTextChange(currentValue, newText);
            tracker.AddSpan(atIndex, visibleTag.Length, userInfo.UserId.ToString(), safeName);
            CommitProgrammaticText(textArea, tracker, newText);

            var newCursorPos = atIndex + visibleTag.Length + 1;
            textField.selectIndex = newCursorPos;
            textField.cursorIndex = newCursorPos;
            SchedulePostInsertCaret(textArea, textField, newText, newCursorPos);

            if (s_InputBindings.TryGetValue(textArea, out var binding))
            {
                binding.PendingAutoSpace = atIndex + visibleTag.Length;
            }
        }

        // How many frames to keep re-asserting the caret after a mention is inserted.
        // Unity pushes the replaced text into the platform keyboard session after the
        // insert returns, and that push resets the session's selection to the end of
        // the text — the per-frame native→UI Toolkit sync would then drag the caret
        // there too (visible when the mention sits mid-text, with words after it).
        private const int k_PostInsertCaretTicks = 5;

        // Longer window used when a fresh keyboard session is being summoned around the
        // caret assertion (session startup takes a few hundred ms and reseats the caret).
        private const int k_RefocusCaretTicks = 40;

        private static void SchedulePostInsertCaret(TextArea textArea, UnityEngine.UIElements.TextField textField, string insertedText, int caret, int ticks = k_PostInsertCaretTicks)
        {
            int remainingTicks = ticks;
            textArea.schedule.Execute(() =>
            {
                remainingTicks--;
                // The user resumed editing; stop fighting them for the caret.
                if (!string.Equals(textField.value, insertedText, StringComparison.Ordinal))
                {
                    remainingTicks = 0;
                    return;
                }
                SetComposerCaret(textField, caret);
            }).Every(16).Until(() => remainingTicks <= 0);
        }
    }
}
