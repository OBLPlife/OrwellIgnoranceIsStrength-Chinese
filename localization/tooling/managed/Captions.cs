using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace OrwellZH
{
    public sealed class CaptionPlayer : MonoBehaviour
    {
        private const string IntroKey = "Orwell 2 Intro Final";
        private sealed class Cue { public double Start, End; public string Text; }
        private sealed class Session
        {
            public PodcastPlayButton Owner;
            public TextMeshProUGUI Label;
            public string Original;
            public CaptionPlayer Player;
        }

        private static Dictionary<string, List<Cue>> library;
        private static Session active;
        private IntroPlayer intro;
        private AudioSource introAudio;
        private TextMeshProUGUI introStyle;
        private GameObject overlay;
        private TextMeshProUGUI overlayText;
        private bool overlayVisible;

        public static void AttachIntro(IntroPlayer owner)
        {
            var player = owner.GetComponent<CaptionPlayer>();
            if (!player) player = owner.gameObject.AddComponent<CaptionPlayer>();
            player.intro = owner;
            player.introAudio = owner.GetComponent<AudioSource>();
            if (owner._skipLabel) player.introStyle = owner._skipLabel.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        public static IEnumerator TryPodcast(PodcastPlayButton button, PodcastSubtitles subtitles, ref string originalText)
        {
            List<Cue> cues;
            var controller = CallVoiceOverController.Instance;
            if (!controller || !controller._podcastVOAudioSource || !controller._podcastVOAudioSource.clip ||
                string.IsNullOrEmpty(button.PodcastId) || !Tracks().TryGetValue(button.PodcastId, out cues)) return null;
            if (active != null) ReleasePodcast(active.Owner);
            var player = controller.GetComponent<CaptionPlayer>();
            if (!player) player = controller.gameObject.AddComponent<CaptionPlayer>();
            var field = subtitles ? subtitles.Textfield : null;
            originalText = field ? field.text : string.Empty;
            var session = new Session { Owner = button, Label = field, Original = originalText, Player = player };
            active = session;
            return player.PlayPodcast(session, cues, controller._podcastVOAudioSource, controller._podcastVOAudioSource.clip,
                controller.IsEndPostcast(button.PodcastId));
        }

        public static void ReleasePodcast(PodcastPlayButton button)
        {
            var current = active;
            if (current == null || current.Owner != button) return;
            active = null;
            if (current.Label) current.Label.text = current.Original;
            if (current.Player) current.Player.SetOverlay(null, null);
        }

        private IEnumerator PlayPodcast(Session session, List<Cue> cues, AudioSource source, AudioClip clip, bool ending)
        {
            while (active == session && source && source.clip == clip)
            {
                string text = At(cues, AudioPosition(source));
                // The stock ending sequence fades out the website while the voice continues.
                bool native = !ending && session.Label && session.Label.isActiveAndEnabled;
                if (session.Label)
                {
                    string labelText = native ? text : string.Empty;
                    if (session.Label.text != labelText) session.Label.text = labelText;
                }
                SetOverlay(native ? null : text, session.Label);
                yield return null;
            }
            if (active == session) ReleasePodcast(session.Owner);
        }

        private static double AudioPosition(AudioSource source)
        {
            var clip = source.clip;
            return clip && clip.frequency > 0 ? (double)source.timeSamples / clip.frequency : source.time;
        }

        private void Update()
        {
            if (!intro) return;
            List<Cue> cues;
            if (!Tracks().TryGetValue(IntroKey, out cues)) return;
            VideoPlayer video = intro._vPlayer;
            bool correctVideo = video && ((video.clip && video.clip.name == IntroKey) ||
                (!string.IsNullOrEmpty(video.url) && Path.GetFileNameWithoutExtension(video.url) == IntroKey));
            if (correctVideo && video.isPlaying)
            {
                SetOverlay(At(cues, video.time), introStyle);
                return;
            }
            var legacy = intro._movieTexturePlayer;
            if (legacy && legacy._movie && legacy.IsPlaying() && introAudio && introAudio.clip &&
                (correctVideo || legacy._movie.name == IntroKey) && introAudio.clip == legacy._movie.audioClip)
            {
                SetOverlay(At(cues, AudioPosition(introAudio)), introStyle);
                return;
            }
            SetOverlay(null, null);
        }

        private void OnDisable() { SetOverlay(null, null); }

        private void OnDestroy()
        {
            if (active != null && active.Player == this) ReleasePodcast(active.Owner);
            if (overlay) Destroy(overlay);
        }

        private void SetOverlay(string value, TextMeshProUGUI style)
        {
            if (string.IsNullOrEmpty(value))
            {
                if (overlay && overlayVisible) overlay.SetActive(false);
                overlayVisible = false;
                return;
            }
            if (!overlay) BuildOverlay(style);
            if (!overlayVisible) overlay.SetActive(true);
            overlayVisible = true;
            if (overlayText.text != value) overlayText.text = value;
        }

        private void BuildOverlay(TextMeshProUGUI style)
        {
            overlay = new GameObject("OrwellZH subtitles", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = overlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = overlay.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            var panel = new GameObject("Subtitle background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var panelRect = (RectTransform)panel.transform;
            panelRect.SetParent(overlay.transform, false);
            panelRect.anchorMin = new Vector2(0.075f, 0.045f);
            panelRect.anchorMax = new Vector2(0.925f, 0.155f);
            panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
            var image = panel.GetComponent<Image>();
            image.color = new Color(0.015f, 0.025f, 0.035f, 0.88f);
            image.raycastTarget = false;
            var label = new GameObject("Subtitle text", typeof(RectTransform), typeof(CanvasRenderer));
            var rt = (RectTransform)label.transform;
            rt.SetParent(panel.transform, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(18f, 5f);
            rt.offsetMax = new Vector2(-18f, -5f);
            overlayText = label.AddComponent<TextMeshProUGUI>();
            if (style && style.font) overlayText.font = style.font;
            overlayText.color = Color.white;
            overlayText.raycastTarget = false;
            overlayText.richText = false;
            overlayText.enableWordWrapping = true;
            overlayText.enableAutoSizing = true;
            overlayText.fontSizeMin = 20f;
            overlayText.fontSizeMax = 36f;
            overlayText.fontSize = 36f;
            overlayText.alignment = TextAlignmentOptions.Center;
        }

        private static string At(List<Cue> cues, double seconds)
        {
            int left = 0, right = cues.Count - 1;
            while (left <= right)
            {
                int mid = left + (right - left) / 2;
                var cue = cues[mid];
                if (seconds < cue.Start) right = mid - 1;
                else if (seconds >= cue.End) left = mid + 1;
                else return cue.Text;
            }
            return string.Empty;
        }

        private static Dictionary<string, List<Cue>> Tracks()
        {
            if (library != null) return library;
            var loaded = new Dictionary<string, List<Cue>>(StringComparer.Ordinal);
            string path = Path.Combine(Path.Combine(Application.streamingAssetsPath, "OrwellZH"), "captions.tsv");
            try
            {
                using (var file = new StreamReader(path, Encoding.UTF8, true))
                {
                    if (file.ReadLine() != "clip\tstart\tend\tzh") throw new FormatException("Unexpected header.");
                    string row;
                    while ((row = file.ReadLine()) != null)
                    {
                        var cells = row.Split('\t');
                        if (cells.Length != 4 || cells[0].Length == 0 || cells[3].Length == 0)
                            throw new FormatException("Incomplete caption.");
                        var cue = new Cue { Start = double.Parse(cells[1], CultureInfo.InvariantCulture),
                            End = double.Parse(cells[2], CultureInfo.InvariantCulture), Text = Decode(cells[3]) };
                        List<Cue> cues;
                        if (!loaded.TryGetValue(cells[0], out cues)) loaded.Add(cells[0], cues = new List<Cue>());
                        if (double.IsNaN(cue.Start) || double.IsNaN(cue.End) || double.IsInfinity(cue.End) ||
                            cue.Start < 0 || cue.End <= cue.Start || (cues.Count > 0 && cue.Start < cues[cues.Count - 1].End))
                            throw new FormatException("Invalid caption time.");
                        cues.Add(cue);
                    }
                }
            }
            catch (Exception ex)
            {
                loaded.Clear();
                Debug.LogWarning("OrwellZH captions: " + ex.Message);
            }
            library = loaded;
            return library;
        }

        private static string Decode(string cell)
        {
            var text = new StringBuilder(cell.Length);
            for (int i = 0; i < cell.Length; i++)
            {
                if (cell[i] != '\\') { text.Append(cell[i]); continue; }
                if (++i >= cell.Length) throw new FormatException("Truncated subtitle escape.");
                switch (cell[i])
                {
                    case 'n': text.Append('\n'); break;
                    case 't': text.Append('\t'); break;
                    case '\\': text.Append('\\'); break;
                    default: throw new FormatException("Invalid subtitle escape.");
                }
            }
            return text.ToString();
        }
    }
}
