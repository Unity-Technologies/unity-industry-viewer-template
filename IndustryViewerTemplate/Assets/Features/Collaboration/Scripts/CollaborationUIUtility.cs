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
    public enum AddAttachmentFailType
    {
        None,
        DuplicateFilePath,
        DuplicateFileName
    }
    
    public static partial class CollaborationUIUtility
    {
        private static readonly string[] Colors = new string[]
        {
            "#E54D2E", // tomatoDark.tomato9
            "#00A2C7", // cyanDark.cyan9
            "#F76B15", // orangeDark.orange9
            "#8E4EC6", // violetDark.violet9
            "#12A594", // tealDark.teal9
            "#46A758", // greenDark.green9
            "#AB4ABA"  // plumDark.plum9
        };
        
        public static Dictionary<string, string> ReactionData = new Dictionary<string, string>()
        {
            { "thumbup", "👍" },
            { "thumbdown", "👎" },
            { "celebrate", "🎉" },
            { "look" , "👀" },
            { "hundred", "💯" },
            { "check", "✅" },
            { "fire", "🔥" },
            { "smiley", "😀" }
        };

        public static Popover NamePopover;
        
        private static Dictionary<OrganizationId, IOrganization> m_AllOrganizations;
        private static Dictionary<OrganizationId, List<IUserInfo>> m_OrganizationMembers;
        private static bool shouldIgnoreKey;
        // In-flight member fetches, keyed per org so callers share one task (single-flight).
        private static Dictionary<OrganizationId, Task> m_MemberFetches;

        public static bool JustDismissedPopover
        {
            get => _justDismissed;
            set
            {
                _justDismissed = value;
                if (_justDismissed)
                {
                    // Reset after a short delay to allow immediate re-triggering
                    Task.Delay(250).ContinueWith(_ => _justDismissed = false);
                }
            }
        }
        private static bool _justDismissed;

        // One tracker per composer TextArea; entries drop out automatically when the UI element is collected.
        private static readonly ConditionalWeakTable<TextArea, MentionSpanTracker> s_MentionTrackers = new();

        public static MentionSpanTracker GetTracker(TextArea textArea) => s_MentionTrackers.GetOrCreateValue(textArea);

        public static void ClearMentions(TextArea textArea)
        {
            if (textArea == null) return;
            GetTracker(textArea).Clear();
            RefreshMentionMirror(textArea, textArea.value);
            if (ReferenceEquals(s_ActiveTypeaheadComposer, textArea))
            {
                s_ActiveTypeaheadComposer = null;
            }
            if (s_InputBindings.TryGetValue(textArea, out var binding))
            {
                binding.PendingAutoSpace = -1;
                // A reset also invalidates any deferred work still in flight for this composer.
                binding.PendingCommit?.Pause();
                binding.TypeaheadRecovery?.Pause();
            }
        }

        // Matches :user[name]{#id} — group 1 = display name, group 2 = user id. The EMIT
        // side of this format lives in MentionSpanTracker.ToCloudFormat; keep them in sync.
        private const string k_CloudMentionPattern = @":user\[([^\]]+)\]\{#([^}]+)\}";

        // The wire format cannot represent ']' in a display name (the pattern above
        // terminates the name at the first ']'), and an unescaped ']' would let a crafted
        // display name forge a mention of another user's id. Brackets are swapped for
        // parentheses at span creation, so the visible text, the span, and the emitted
        // wire text always agree and always round-trip.
        internal static string SanitizeMentionName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            return name.Replace('[', '(').Replace(']', ')');
        }

        /// <summary>
        /// Returns the composer text in the cloud wire format, with confirmed mentions
        /// converted to :user[name]{#id}.
        /// </summary>
        public static string GetCloudText(TextArea textArea)
        {
            // Convert from the INNER field's buffer: the span pipeline tracks it, and it
            // can be ahead of the TextArea's cached value when an on-screen keyboard
            // commits text that only the poll observed.
            var textField = textArea.Q<UnityEngine.UIElements.TextField>();
            return GetTracker(textArea).ToCloudFormat(textField != null ? textField.value : textArea.value);
        }

        /// <summary>
        /// Loads stored cloud-format text into a composer for editing: each :user[name]{#id}
        /// becomes plain "@Name" text backed by a mention span, ready for re-conversion by
        /// <see cref="GetCloudText"/> at save time.
        /// </summary>
        public static void LoadCloudTextIntoComposer(TextArea textArea, string cloudText)
        {
            var tracker = GetTracker(textArea);
            tracker.Clear();

            string plainText = cloudText ?? string.Empty;
            if (!string.IsNullOrEmpty(plainText))
            {
                var matches = Regex.Matches(plainText, k_CloudMentionPattern);
                if (matches.Count > 0)
                {
                    var builder = new StringBuilder(plainText.Length);
                    int cursor = 0;
                    foreach (Match match in matches)
                    {
                        builder.Append(plainText, cursor, match.Index - cursor);
                        var name = match.Groups[1].Value;
                        var visible = "@" + name;
                        tracker.AddSpan(builder.Length, visible.Length, match.Groups[2].Value, name);
                        builder.Append(visible);
                        cursor = match.Index + match.Length;
                    }
                    builder.Append(plainText, cursor, plainText.Length - cursor);
                    plainText = builder.ToString();
                }
            }

            CommitProgrammaticText(textArea, tracker, plainText);
        }

        // Owns the tail of every programmatic composer-text mutation: the input-dedupe
        // snapshot, the silent value write, and the mirror repaint must always move
        // together — a site that skips the snapshot has its own write re-processed as a
        // user edit (dissolving fresh spans); one that skips the repaint leaves stale or
        // invisible text (the editable ink is transparent once the mirror owns rendering).
        private static void CommitProgrammaticText(TextArea textArea, MentionSpanTracker tracker, string newText)
        {
            tracker.LastObservedText = newText;
            textArea.SetValueWithoutNotify(newText);
            RefreshMentionMirror(textArea, newText);
        }

        // Display color for mentions, shared by rendered comments (ParseUserTags) and the
        // composer highlight mirror.
        private const string k_MentionColorHex = "#0070CA";


        public static string ParseUserTags(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return Regex.Replace(text, k_CloudMentionPattern, $"<color={k_MentionColorHex}>@$1</color>");
        }
        
        public static bool RepeatedAttachment(GridView gridView, IAnnotation annotation, string filePath, out AddAttachmentFailType type)
        {
            var existingList = gridView.itemsSource as List<Attachment>;
            var fileName = Path.GetFileName(filePath);
            if (existingList != null)
            {
                if (existingList.Any(x =>
                        string.Equals(x.FilePath, filePath, StringComparison.CurrentCultureIgnoreCase)))
                {
                    type = AddAttachmentFailType.DuplicateFilePath;
                    return true;
                }
                if (existingList.Any(x =>
                        string.Equals(x.FileName, fileName, StringComparison.CurrentCultureIgnoreCase)))
                {
                    type = AddAttachmentFailType.DuplicateFileName;
                    return true;
                }
            }

            if (annotation == null || annotation.Attachments == null || annotation.Attachments.Count <= 0)
            {
                type = AddAttachmentFailType.None;
                return false;
            }
            
            foreach (var annotationAttachment in annotation.Attachments)
            {
                if (annotationAttachment is not IFileAttachment fileAttachment) continue;
                if (string.Equals(fileAttachment.FilePath, fileName))
                {
                    type = AddAttachmentFailType.DuplicateFileName;
                    return true;
                }
            }
            type = AddAttachmentFailType.None;
            return false;
        }


        public static void CheckValidInput(TextArea textArea, GridView gridView, VisualElement sendIconButton)
        {
            bool invalid = !CheckTextAreaValidity(textArea);
            var existing = gridView.itemsSource as List<Attachment>;
            bool hasAttachment = existing != null && existing.Count > 0;
            gridView.style.display = hasAttachment? DisplayStyle.Flex: DisplayStyle.None;
            if (NetworkDetector.IsOffline)
            {
                sendIconButton.SetEnabled(false);
                return;
            }
            if (hasAttachment)
            {
                sendIconButton.SetEnabled(true);
            } else if (invalid)
            {
                sendIconButton.SetEnabled(false);
            }
            else
            {
                sendIconButton.SetEnabled(true);
            }
        }

        private static bool CheckTextAreaValidity(TextArea textArea)
        {
            var value = textArea.value;
            bool validity = !(string.IsNullOrEmpty(value) || string.IsNullOrWhiteSpace(value) || value.Length > textArea.maxLength);
            return validity;
        }
        
        public static string ReturnInitials(string nameLabelText)
        {
            if (string.IsNullOrWhiteSpace(nameLabelText))
                return "";

            var parts = nameLabelText.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
    
            if (parts.Length == 0)
                return "";
    
            if (parts.Length == 1)
                return parts[0][0].ToString().ToUpper();
    
            return (parts[0][0].ToString() + parts[parts.Length - 1][0].ToString()).ToUpper();
        }
        
        public static Color GetRandomBackgroundColorAsUnityColor(string randomColorSeed = null)
        {
            string hexColor = GetRandomBackgroundColor(randomColorSeed);
            if (ColorUtility.TryParseHtmlString(hexColor, out Color color))
            {
                return color;
            }
            return Color.white; // fallback
        }
        
        private static string GetRandomBackgroundColor(string randomColorSeed = null)
        {
            if (string.IsNullOrEmpty(randomColorSeed))
            {
                return Colors[0];
            }

            /*int lastCharIndex = randomColorSeed.Length - 1;
            int lastCharCode = (int)randomColorSeed[lastCharIndex];
            int colorIndex = lastCharCode % Colors.Length;*/
            
            // Use hash of entire string instead of just last character
            int hash = randomColorSeed.GetHashCode();
            int colorIndex = Math.Abs(hash) % Colors.Length;

            return Colors[colorIndex];
        }

        public static bool IsSupportedImageFormat(string filePath)
        {
            var extension = System.IO.Path.GetExtension(filePath)?.ToLowerInvariant();
            return extension switch
            {
                ".jpg" or ".jpeg" => true,
                ".png" => true,
                ".bmp" => true,
                ".tga" => true,
                ".tiff" or ".tif" => true,
                ".gif" => false,  // Unity loads only first frame
                ".webp" => false, // Not natively supported
                ".svg" => false,  // Not supported
                _ => false
            };
        }
    }
}
