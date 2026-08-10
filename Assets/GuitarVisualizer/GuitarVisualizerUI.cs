using System;
using UnityEngine;
using UnityEngine.UI;

namespace GuitarVisualizer
{
    /// <summary>
    /// Builds a dark, FX-console-inspired 2D UI at runtime and drives it from
    /// <see cref="GuitarInputController"/> (orb, spectrum bars, meter, status).
    /// </summary>
    [DisallowMultipleComponent]
    public class GuitarVisualizerUI : MonoBehaviour
    {
        private const int BarCount = 64;

        [SerializeField] private GuitarInputController input;

        [Header("Look")]
        [SerializeField] private Color backgroundColor = new Color(0.04f, 0.04f, 0.045f, 1f);
        [SerializeField] private Color panelColor = new Color(0.08f, 0.08f, 0.09f, 0.92f);
        [SerializeField] private Color gold = new Color(0.93f, 0.74f, 0.32f, 1f);
        [SerializeField] private Color amber = new Color(1f, 0.55f, 0.18f, 1f);
        [SerializeField] private Color statusColor = new Color(0.72f, 0.70f, 0.64f, 1f);

        private RectTransform _orbCore;
        private RectTransform _orbRing;
        private Image _orbCoreImage;
        private Image _orbRingImage;
        private Image[] _barImages;
        private Image _meterFill;
        private Component _statusText;
        private float _pulsePhase;
        private Texture2D _whiteTex;
        private Sprite _whiteSprite;

        // -------------------------------------------------------------------------
        // FUTURE UI HOOKS
        // Pitch detection: add a centered note / Hz readout next to the orb.
        // Distortion: drive orb edge roughness / chromatic fringe from drive amount.
        // Delay: trail / echo rings behind the orb synced to delay time.
        // Other FX: map pedal parameters to accent color shifts and meter peaks.
        // -------------------------------------------------------------------------

        private void Awake()
        {
            if (input == null)
                input = GetComponent<GuitarInputController>();

            if (input == null)
                input = FindFirstObjectByType<GuitarInputController>();

            BuildUi();
            ApplyCameraBackdrop();
        }

        private void Update()
        {
            if (input == null)
                return;

            float vol = Mathf.Clamp01(input.Volume01);
            _pulsePhase += Time.deltaTime * (1.2f + vol * 4f);

            UpdateOrb(vol);
            UpdateSpectrum(vol);
            UpdateMeter(vol);
            UpdateStatus();
        }

        private void OnDestroy()
        {
            if (_whiteSprite != null)
                Destroy(_whiteSprite);
            if (_whiteTex != null)
                Destroy(_whiteTex);
        }

        private void ApplyCameraBackdrop()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = backgroundColor;
        }

        private void BuildUi()
        {
            // Display-only UI - no EventSystem required (project uses Input System only).

            var canvasGo = new GameObject("GuitarVisualizerCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var root = canvasGo.GetComponent<RectTransform>();

            // Full-bleed charcoal backdrop
            CreateImage(root, "Backdrop", backgroundColor, stretch: true);

            // Soft vignette panels
            CreateImage(root, "TopWash", new Color(0.06f, 0.05f, 0.04f, 0.55f),
                anchorMin: new Vector2(0f, 0.78f), anchorMax: Vector2.one);
            CreateImage(root, "BottomWash", new Color(0.03f, 0.03f, 0.03f, 0.7f),
                anchorMin: Vector2.zero, anchorMax: new Vector2(1f, 0.28f));

            // Header
            CreateLabel(root, "Header", "GUITAR // UNITY", 54, gold, FontStyle.Bold,
                anchorMin: new Vector2(0.05f, 0.88f), anchorMax: new Vector2(0.95f, 0.98f),
                alignment: TextAnchor.MiddleLeft);

            // Status
            _statusText = CreateLabel(root, "Status", "Input: --  |  Audio: waiting", 22, statusColor, FontStyle.Normal,
                anchorMin: new Vector2(0.05f, 0.82f), anchorMax: new Vector2(0.7f, 0.90f),
                alignment: TextAnchor.MiddleLeft);

            // Instruction footer
            CreateLabel(root, "Instructions",
                "Monitor through UAD Console  |  Unity reads input for visual response",
                18, new Color(0.55f, 0.52f, 0.45f, 1f), FontStyle.Normal,
                anchorMin: new Vector2(0.05f, 0.015f), anchorMax: new Vector2(0.7f, 0.07f),
                alignment: TextAnchor.MiddleLeft);

            BuildOrb(root);
            BuildSpectrum(root);
            BuildMeter(root);
        }

        private void BuildOrb(RectTransform parent)
        {
            var stage = CreateRect(parent, "OrbStage",
                anchorMin: new Vector2(0.18f, 0.28f), anchorMax: new Vector2(0.82f, 0.82f));

            _orbRing = CreateImage(stage, "OrbRing", new Color(gold.r, gold.g, gold.b, 0.35f),
                anchorMin: new Vector2(0.5f, 0.5f), anchorMax: new Vector2(0.5f, 0.5f),
                size: new Vector2(320f, 320f)).rectTransform;
            _orbRingImage = _orbRing.GetComponent<Image>();

            _orbCore = CreateImage(stage, "OrbCore", new Color(amber.r, amber.g, amber.b, 0.85f),
                anchorMin: new Vector2(0.5f, 0.5f), anchorMax: new Vector2(0.5f, 0.5f),
                size: new Vector2(180f, 180f)).rectTransform;
            _orbCoreImage = _orbCore.GetComponent<Image>();

            // Inner dark pupil for premium FX look
            CreateImage(stage, "OrbInner", new Color(0.05f, 0.04f, 0.03f, 0.9f),
                anchorMin: new Vector2(0.5f, 0.5f), anchorMax: new Vector2(0.5f, 0.5f),
                size: new Vector2(70f, 70f));
        }

        private void BuildSpectrum(RectTransform parent)
        {
            var barRoot = CreateRect(parent, "Spectrum",
                anchorMin: new Vector2(0.05f, 0.08f), anchorMax: new Vector2(0.78f, 0.26f));

            CreateImage(barRoot, "SpectrumFrame", panelColor, stretch: true);

            var strip = CreateRect(barRoot, "Bars",
                anchorMin: new Vector2(0.02f, 0.12f), anchorMax: new Vector2(0.98f, 0.92f));

            _barImages = new Image[BarCount];
            float step = 1f / BarCount;
            for (int i = 0; i < BarCount; i++)
            {
                float x0 = i * step;
                float x1 = x0 + step * 0.72f;
                var img = CreateImage(strip, $"Bar_{i}", new Color(gold.r, gold.g, gold.b, 0.25f),
                    anchorMin: new Vector2(x0, 0f), anchorMax: new Vector2(x1, 0.08f));
                img.type = Image.Type.Simple;
                _barImages[i] = img;
            }
        }

        private void BuildMeter(RectTransform parent)
        {
            var meterRoot = CreateRect(parent, "InputMeter",
                anchorMin: new Vector2(0.86f, 0.12f), anchorMax: new Vector2(0.95f, 0.78f));

            CreateImage(meterRoot, "MeterFrame", panelColor, stretch: true);

            CreateLabel(meterRoot, "MeterLabel", "IN", 18, gold, FontStyle.Bold,
                anchorMin: new Vector2(0f, 0.92f), anchorMax: new Vector2(1f, 1f),
                alignment: TextAnchor.MiddleCenter);

            var track = CreateImage(meterRoot, "MeterTrack", new Color(0.12f, 0.11f, 0.1f, 1f),
                anchorMin: new Vector2(0.28f, 0.06f), anchorMax: new Vector2(0.72f, 0.90f));

            _meterFill = CreateImage(track.rectTransform, "MeterFill", amber,
                anchorMin: new Vector2(0f, 0f), anchorMax: new Vector2(1f, 0.02f));
        }

        private void UpdateOrb(float vol)
        {
            float pulse = 1f + Mathf.Sin(_pulsePhase) * (0.015f + vol * 0.04f);
            float core = (180f + vol * 160f) * pulse;
            float ring = (300f + vol * 220f) * pulse;

            _orbCore.sizeDelta = new Vector2(core, core);
            _orbRing.sizeDelta = new Vector2(ring, ring);

            Color coreCol = Color.Lerp(gold, amber, vol);
            coreCol.a = 0.55f + vol * 0.4f;
            _orbCoreImage.color = coreCol;

            Color ringCol = Color.Lerp(new Color(gold.r, gold.g, gold.b, 0.2f), amber, vol * 0.8f);
            ringCol.a = 0.2f + vol * 0.55f;
            _orbRingImage.color = ringCol;
        }

        private void UpdateSpectrum(float vol)
        {
            float[] spectrum = input.Spectrum;
            if (spectrum == null || spectrum.Length == 0)
                return;

            int binsPerBar = Mathf.Max(1, spectrum.Length / BarCount);
            for (int i = 0; i < BarCount; i++)
            {
                float peak = 0f;
                int start = i * binsPerBar;
                int end = Math.Min(spectrum.Length, start + binsPerBar);
                for (int b = start; b < end; b++)
                    peak = Mathf.Max(peak, spectrum[b]);

                // Mild log-ish boost so quieter guitar still reads on the bars.
                float h = Mathf.Clamp01(Mathf.Sqrt(peak) * 4.5f + vol * 0.05f);
                var rt = _barImages[i].rectTransform;
                rt.anchorMin = new Vector2(rt.anchorMin.x, 0f);
                rt.anchorMax = new Vector2(rt.anchorMax.x, Mathf.Lerp(0.05f, 1f, h));

                Color c = Color.Lerp(gold, amber, h);
                c.a = 0.25f + h * 0.75f;
                _barImages[i].color = c;
            }
        }

        private void UpdateMeter(float vol)
        {
            _meterFill.rectTransform.anchorMax = new Vector2(1f, Mathf.Lerp(0.02f, 1f, vol));
            _meterFill.color = Color.Lerp(gold, amber, vol);
        }

        private void UpdateStatus()
        {
            string device = string.IsNullOrEmpty(input.ActiveDeviceName) ? "--" : input.ActiveDeviceName;
            string live = input.IsLive ? "LIVE" : "IDLE";
            SetText(_statusText, $"Input: {device}    |    Audio: {live}");
        }

        private RectTransform CreateRect(RectTransform parent, string name,
            Vector2? anchorMin = null, Vector2? anchorMax = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin ?? Vector2.zero;
            rt.anchorMax = anchorMax ?? Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        private Image CreateImage(RectTransform parent, string name, Color color,
            bool stretch = false,
            Vector2? anchorMin = null, Vector2? anchorMax = null,
            Vector2? size = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);

            if (stretch)
            {
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            else
            {
                rt.anchorMin = anchorMin ?? new Vector2(0.5f, 0.5f);
                rt.anchorMax = anchorMax ?? new Vector2(0.5f, 0.5f);
                if (size.HasValue)
                    rt.sizeDelta = size.Value;
                else
                {
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                }
            }

            var img = go.GetComponent<Image>();
            img.sprite = GetWhiteSprite();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private Component CreateLabel(RectTransform parent, string name, string content, int fontSize,
            Color color, FontStyle style, Vector2 anchorMin, Vector2 anchorMax, TextAnchor alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            // Prefer TextMeshPro when the TMPro assembly is available; otherwise legacy UI Text.
            Type tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro")
                           ?? Type.GetType("TMPro.TextMeshProUGUI, Unity.ugui");
            if (tmpType != null)
            {
                var tmp = go.AddComponent(tmpType);
                SetTextProperty(tmp, "text", content);
                SetTextProperty(tmp, "fontSize", (float)fontSize);
                SetTextProperty(tmp, "color", color);
                SetTextProperty(tmp, "alignment", MapTmpAlignment(alignment));
                SetTextProperty(tmp, "enableWordWrapping", false);
                SetTextProperty(tmp, "overflowMode", 0);
                SetTextProperty(tmp, "raycastTarget", false);
                return tmp;
            }

            var text = go.AddComponent<Text>();
            text.text = content;
            text.fontSize = fontSize;
            text.color = color;
            text.fontStyle = style;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (text.font == null)
                text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return text;
        }

        private static object MapTmpAlignment(TextAnchor alignment)
        {
            // TMPro.TextAlignmentOptions numeric values used by reflection fallback.
            switch (alignment)
            {
                case TextAnchor.MiddleLeft: return 513;   // MidlineLeft
                case TextAnchor.MiddleCenter: return 514; // Midline
                case TextAnchor.MiddleRight: return 516;  // MidlineRight
                case TextAnchor.UpperLeft: return 257;    // TopLeft
                default: return 514;
            }
        }

        private static void SetText(Component textComponent, string value)
        {
            if (textComponent == null)
                return;

            if (textComponent is Text legacy)
            {
                legacy.text = value;
                return;
            }

            SetTextProperty(textComponent, "text", value);
        }

        private static void SetTextProperty(object target, string propertyName, object value)
        {
            var prop = target.GetType().GetProperty(propertyName);
            if (prop != null && prop.CanWrite)
            {
                try
                {
                    if (value != null && prop.PropertyType.IsEnum)
                        value = Enum.ToObject(prop.PropertyType, Convert.ToInt32(value));
                    prop.SetValue(target, value, null);
                }
                catch
                {
                    // Ignore unavailable TMP properties across package variants.
                }
            }
        }

        private Sprite GetWhiteSprite()
        {
            if (_whiteSprite != null)
                return _whiteSprite;

            _whiteTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            _whiteTex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            _whiteTex.Apply();
            _whiteSprite = Sprite.Create(_whiteTex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
            return _whiteSprite;
        }
    }
}
