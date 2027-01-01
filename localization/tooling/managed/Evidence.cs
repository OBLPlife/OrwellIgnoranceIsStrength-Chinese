using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OrwellZH
{
    public sealed class EvidenceLayout : MonoBehaviour
    {
        private TextMeshProUGUI label;
        private TextDataChunk[] chunks;
        private readonly Dictionary<TextDataChunk, List<Selectable>> spare = new Dictionary<TextDataChunk, List<Selectable>>();
        private Vector2 lastSize;
        private Vector3 lastPosition;
        private string lastText;
        private bool dirty = true;
        private bool updating;

        public static void Attach(TextDataChunk chunk)
        {
            EvidenceLayout layout = chunk.GetComponent<EvidenceLayout>();
            if (!layout) layout = chunk.gameObject.AddComponent<EvidenceLayout>();
            layout.label = chunk.GetComponent<TextMeshProUGUI>();
            layout.chunks = chunk.GetComponents<TextDataChunk>();
            layout.dirty = true;
        }

        private void OnEnable()
        {
            dirty = true;
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
        }

        private void OnDisable()
        {
            TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
        }

        private void OnDestroy()
        {
            foreach (var pool in spare.Values)
                foreach (var button in pool)
                    if (button) Destroy(button.gameObject);
        }

        private void OnTextChanged(Object obj)
        {
            if (!updating && obj == label) dirty = true;
        }

        // The character indices here refer to TMP's rendered text, not to markup or UTF-8 bytes.
        private static bool NextLine(TMP_Text text, int end, ref int cursor, out Rect bounds)
        {
            var info = text.textInfo;
            bounds = new Rect();
            while (cursor < end)
            {
                int line = info.characterInfo[cursor].lineNumber;
                bool any = false;
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                do
                {
                    int index = cursor++;
                    var c = info.characterInfo[index];
                    if (!c.isVisible || index >= text.maxVisibleCharacters || line >= text.maxVisibleLines ||
                        (text.overflowMode == TextOverflowModes.Page && c.pageNumber + 1 != text.pageToDisplay)) continue;
                    minX = Mathf.Min(minX, Mathf.Min(c.bottomLeft.x, c.origin));
                    maxX = Mathf.Max(maxX, Mathf.Max(c.topRight.x, c.xAdvance));
                    minY = Mathf.Min(minY, c.descender);
                    maxY = Mathf.Max(maxY, c.ascender);
                    any = true;
                }
                while (cursor < end && info.characterInfo[cursor].lineNumber == line);
                if (!any) continue;
                bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
                return true;
            }
            return false;
        }

        private static int End(TMP_Text text, TMP_LinkInfo link)
        {
            return Mathf.Min(text.textInfo.characterCount, link.linkTextfirstCharacterIndex + link.linkTextLength);
        }

        public static int FindLink(TMP_Text text, Vector3 screenPosition, Camera camera)
        {
            Vector2 point;
            if (!text || text.textInfo == null ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(text.rectTransform, screenPosition, camera, out point)) return -1;
            var info = text.textInfo;
            for (int i = 0; i < info.linkCount; i++)
            {
                var link = info.linkInfo[i];
                int cursor = link.linkTextfirstCharacterIndex;
                if (cursor < 0) continue;
                int end = End(text, link);
                Rect bounds;
                while (NextLine(text, end, ref cursor, out bounds))
                    if (bounds.Contains(point)) return i;
            }
            return -1;
        }

        private static bool Matches(TMP_LinkInfo link, TextDataChunk chunk)
        {
            return !string.IsNullOrEmpty(chunk.Id) && link.hashCode == chunk.IdHash && link.GetLinkID() == chunk.Id;
        }

        // In-game names can change length after the original Start() cached these markup offsets.
        public static void RefreshLink(TextDataChunk chunk, ref TMP_LinkInfo? cached)
        {
            var text = chunk.GetComponent<TextMeshProUGUI>();
            if (!text || !text.gameObject.activeInHierarchy) return;
            if (text.havePropertiesChanged) text.ForceMeshUpdate();
            var info = text.textInfo;
            if (info == null) return;
            for (int i = 0; i < info.linkCount; i++)
                if (Matches(info.linkInfo[i], chunk)) { cached = info.linkInfo[i]; return; }
            cached = null;
        }

        private void LateUpdate()
        {
            if (!label || chunks == null || !label.isActiveAndEnabled) return;
            var rt = label.rectTransform;
            if (!dirty && lastSize == rt.rect.size && lastPosition == rt.localPosition && lastText == label.text) return;
            dirty = false;
            updating = true;
            try
            {
                if (label.havePropertiesChanged || lastSize != rt.rect.size) label.ForceMeshUpdate();
                lastSize = rt.rect.size;
                lastPosition = rt.localPosition;
                lastText = label.text;
                var info = label.textInfo;
                if (info == null) return;
                foreach (var chunk in chunks)
                {
                    if (!chunk) continue;
                    for (int i = 0; i < info.linkCount; i++)
                    {
                        var link = info.linkInfo[i];
                        if (!Matches(link, chunk)) continue;
                        LayoutChunk(chunk, link);
                        break;
                    }
                }
            }
            finally { updating = false; }
        }

        private void LayoutChunk(TextDataChunk chunk, TMP_LinkInfo link)
        {
            var buttons = chunk.BackgroundButtons;
            // The stock animation caches original widths and iterates this list while the flash runs.
            foreach (var button in buttons)
            {
                if (button && button.GetComponent<ChunkBoxDiscoveryAnimation>()) { dirty = true; return; }
            }
            int cursor = link.linkTextfirstCharacterIndex, end = End(label, link), used = 0;
            if (cursor < 0) return;
            Rect bounds;
            bool chat = chunk.GetComponentInParent<Orwell.Documents.Chat>() != null;
            while (NextLine(label, end, ref cursor, out bounds))
            {
                if (used >= buttons.Count)
                {
                    var newButton = ExtraButton(chunk);
                    if (!newButton) { dirty = true; return; }
                    buttons.Add(newButton);
                }
                var target = buttons[used++];
                if (!target) continue;
                Place((RectTransform)target.transform, label.rectTransform, bounds, chat);
            }
            // Layout arriving on the next TMP frame can temporarily have no visible glyphs.
            if (used == 0) return;
            List<Selectable> pool;
            if (!spare.TryGetValue(chunk, out pool)) spare.Add(chunk, pool = new List<Selectable>());
            while (buttons.Count > used)
            {
                int last = buttons.Count - 1;
                var button = buttons[last];
                buttons.RemoveAt(last);
                if (!button) continue;
                button.gameObject.SetActive(false);
                pool.Add(button);
            }
        }

        private Selectable ExtraButton(TextDataChunk chunk)
        {
            var buttons = chunk.BackgroundButtons;
            Selectable sample = buttons.Count == 0 ? null : buttons[0];
            Selectable button = null;
            List<Selectable> pool;
            if (spare.TryGetValue(chunk, out pool))
            {
                while (pool.Count > 0 && !button)
                {
                    int last = pool.Count - 1;
                    button = pool[last];
                    pool.RemoveAt(last);
                }
            }
            if (!button)
            {
                GameObject template = sample ? sample.gameObject : null;
                if (!template && ContentImportPrefabs.Instance)
                    template = chunk.HasConflictingDataChunks() ? ContentImportPrefabs.Instance._chunkBoxConflicting : ContentImportPrefabs.Instance._chunkBoxNormal;
                if (!template) return null;
                button = ((GameObject)Instantiate(template)).GetComponent<Selectable>();
            }
            if (!button) return null;
            var rt = (RectTransform)button.transform;
            if (sample)
            {
                rt.SetParent(sample.transform.parent, false);
                rt.SetSiblingIndex(sample.transform.GetSiblingIndex());
                button.colors = sample.colors;
                button.interactable = sample.interactable;
            }
            else ChunkBoxDrawing.ReparentAsPredecessorSibling(rt, chunk.transform);
            var flash = button.GetComponent<ChunkFlashAnimation>();
            if (!flash) flash = button.gameObject.AddComponent<ChunkFlashAnimation>();
            var sampleFlash = sample ? sample.GetComponent<ChunkFlashAnimation>() : null;
            if (sampleFlash) { flash.enabled = sampleFlash.enabled; flash.PerformAnimation = sampleFlash.PerformAnimation; }
            button.gameObject.SetActive(sample ? sample.gameObject.activeSelf : chunk.WasDiscovered && chunk._chunkUIUnlocked);
            return button;
        }

        private static void Place(RectTransform button, RectTransform text, Rect glyphs, bool chat)
        {
            var parent = button.parent;
            if (!parent) return;
            var bottomLeft = parent.InverseTransformPoint(text.TransformPoint(glyphs.xMin - (chat ? 0f : 5f), glyphs.yMin - (chat ? 3f : 0f), 0));
            var topRight = parent.InverseTransformPoint(text.TransformPoint(glyphs.xMax + 5f, glyphs.yMax + (chat ? 5f : 10f), 0));
            button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
            button.localScale = Vector3.one;
            button.localRotation = Quaternion.identity;
            button.sizeDelta = new Vector2(Mathf.Abs(topRight.x - bottomLeft.x), Mathf.Abs(topRight.y - bottomLeft.y));
            button.localPosition = new Vector3(Mathf.Min(bottomLeft.x, topRight.x), Mathf.Max(bottomLeft.y, topRight.y), 0f);
        }
    }
}
