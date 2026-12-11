using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// Tier-1 tactile button response: smooth unscaled spring hover/press scaling and optional click SE.
    /// Dormant outside PlayMode so EditMode tests and static captures remain 100% deterministic.
    /// </summary>
    public sealed class UiButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public float HoverScale = 1.032f;
        public float PressScale = 0.962f;
        public float LerpSpeed = 16f;
        public bool PlayClickSe = true;

        private bool _hovered;
        private bool _pressed;
        private Vector3 _baseScale = Vector3.one;
        private bool _initialized;

        private void Awake()
        {
            _baseScale = transform.localScale;
            _initialized = true;
        }

        private void OnEnable()
        {
            if (!_initialized)
            {
                _baseScale = transform.localScale;
                _initialized = true;
            }
            _hovered = false;
            _pressed = false;
            transform.localScale = _baseScale;
        }

        private void OnDisable()
        {
            _hovered = false;
            _pressed = false;
            if (_initialized) transform.localScale = _baseScale;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            float mult = _pressed ? PressScale : (_hovered ? HoverScale : 1f);
            Vector3 target = _baseScale * mult;
            float t = Mathf.Clamp01(Time.unscaledDeltaTime * LerpSpeed);
            transform.localScale = Vector3.Lerp(transform.localScale, target, t);
        }

        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) { _hovered = false; _pressed = false; }

        public void OnPointerDown(PointerEventData eventData)
        {
            _pressed = true;
            if (Application.isPlaying && PlayClickSe)
            {
                var btn = GetComponent<Button>();
                if (btn == null || btn.interactable)
                {
                    GameServices.Audio?.PlaySe("se/ui_click");
                }
            }
        }

        public void OnPointerUp(PointerEventData eventData) => _pressed = false;
    }

    /// <summary>
    /// Slow hypnotic rotation for background Astral Sigils (PlayMode only).
    /// </summary>
    public sealed class UiAmbientSpinner : MonoBehaviour
    {
        public float DegreesPerSecond = 5.5f;

        private void Update()
        {
            if (!Application.isPlaying) return;
            transform.Rotate(0f, 0f, -DegreesPerSecond * Time.unscaledDeltaTime);
        }
    }

    /// <summary>
    /// Periodic diagonal specular shimmer sweep across primary golden CTA buttons (PlayMode only).
    /// </summary>
    public sealed class UiShimmerSweep : MonoBehaviour
    {
        public float PeriodSeconds = 3.4f;
        public float SweepDuration = 0.75f;

        private RectTransform _rt;
        private float _timer;

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
        }

        private void OnEnable()
        {
            _timer = 0f;
            if (_rt != null)
            {
                _rt.anchorMin = new Vector2(-0.45f, 0f);
                _rt.anchorMax = new Vector2(-0.05f, 1f);
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || _rt == null) return;
            _timer += Time.unscaledDeltaTime;
            float cycle = _timer % PeriodSeconds;
            if (cycle <= SweepDuration)
            {
                float p = cycle / SweepDuration;
                float x = Mathf.Lerp(-0.45f, 1.10f, p);
                _rt.anchorMin = new Vector2(x, 0f);
                _rt.anchorMax = new Vector2(x + 0.36f, 1f);
                _rt.offsetMin = Vector2.zero;
                _rt.offsetMax = Vector2.zero;
            }
            else
            {
                _rt.anchorMin = new Vector2(-0.45f, 0f);
                _rt.anchorMax = new Vector2(-0.05f, 1f);
            }
        }
    }

    /// <summary>
    /// Smooth 0.18s ease-out fade when a screen or modal opens in PlayMode.
    /// </summary>
    public sealed class UiPanelReveal : MonoBehaviour
    {
        public float Duration = 0.18f;
        private CanvasGroup _group;
        private float _elapsed;

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            _group = GetComponent<CanvasGroup>();
            if (_group == null) _group = gameObject.AddComponent<CanvasGroup>();
            _group.alpha = 0f;
            _elapsed = 0f;
        }

        private void Update()
        {
            if (!Application.isPlaying || _group == null || _group.alpha >= 0.999f) return;
            _elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, Duration));
            _group.alpha = 1f - Mathf.Pow(1f - t, 3f);
        }
    }

    /// <summary>
    /// Gentle alive breathing motion for hero portraits on Title / Gacha screens (PlayMode only).
    /// </summary>
    public sealed class UiHeroBreather : MonoBehaviour
    {
        public float Speed = 1.65f;
        public float ScaleAmpY = 0.012f;
        public float ShiftAmpY = 3.2f;

        private RectTransform _rt;
        private Vector2 _basePos;
        private Vector3 _baseScale = Vector3.one;
        private float _phase;
        private bool _captured;

        private void OnEnable()
        {
            _rt = GetComponent<RectTransform>();
            if (!_captured && _rt != null)
            {
                _basePos = _rt.anchoredPosition;
                _baseScale = _rt.localScale;
                _captured = true;
            }
        }

        private void OnDisable()
        {
            if (_captured && _rt != null)
            {
                _rt.anchoredPosition = _basePos;
                _rt.localScale = _baseScale;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || _rt == null || !_captured) return;
            _phase += Time.unscaledDeltaTime * Speed;
            float s = Mathf.Sin(_phase);
            _rt.localScale = new Vector3(_baseScale.x * (1f - s * ScaleAmpY * 0.35f), _baseScale.y * (1f + s * ScaleAmpY), _baseScale.z);
            _rt.anchoredPosition = _basePos + new Vector2(0f, s * ShiftAmpY);
        }
    }

    /// <summary>
    /// Soft alpha/scale breathing pulse for carets, ready highlights, and active indicators (PlayMode only).
    /// </summary>
    public sealed class UiPulseGlow : MonoBehaviour
    {
        public float Speed = 3.2f;
        public float MinAlpha = 0.35f;
        public float MaxAlpha = 1.0f;

        private Graphic _graphic;
        private float _phase;

        private void Awake() => _graphic = GetComponent<Graphic>();

        private void Update()
        {
            if (!Application.isPlaying || _graphic == null) return;
            _phase += Time.unscaledDeltaTime * Speed;
            float a = Mathf.Lerp(MinAlpha, MaxAlpha, (Mathf.Sin(_phase) + 1f) * 0.5f);
            Color c = _graphic.color;
            c.a = a;
            _graphic.color = c;
        }
    }

    /// <summary>
    /// Lightweight drifting ambient starlight & golden dust motes for living Title / Lobby / Gacha backdrops (PlayMode only).
    /// </summary>
    public sealed class UiAmbientParticles : MonoBehaviour
    {
        private struct Mote
        {
            public RectTransform Rect;
            public Image Img;
            public float X;
            public float Y;
            public float SpeedY;
            public float SwayAmp;
            public float SwayFreq;
            public float Phase;
            public float BaseAlpha;
        }

        public int Count = 16;
        public Color PrimaryColor = new Color(1.00f, 0.88f, 0.55f, 0.52f);
        public Color SecondaryColor = new Color(0.42f, 0.86f, 1.00f, 0.40f);

        private Mote[] _motes;

        public static UiAmbientParticles Attach(Transform parent, Color primary, Color secondary, int count = 16)
        {
            if (parent == null) return null;
            var go = new GameObject("AmbientParticles", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var fx = go.AddComponent<UiAmbientParticles>();
            fx.PrimaryColor = primary;
            fx.SecondaryColor = secondary;
            fx.Count = Mathf.Clamp(count, 4, 32);
            return fx;
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            SpawnMotes();
        }

        private void SpawnMotes()
        {
            if (_motes != null) return;
            Sprite glowSp = UiTheme.GetRadialGlowSprite(Color.white);
            _motes = new Mote[Count];
            for (int i = 0; i < Count; i++)
            {
                var go = new GameObject($"Mote_{i}", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(transform, false);
                var rt = go.GetComponent<RectTransform>();
                float size = (i % 3 == 0) ? 14f : ((i % 3 == 1) ? 9f : 6f);
                rt.sizeDelta = new Vector2(size, size);
                var img = go.GetComponent<Image>();
                img.sprite = glowSp;
                img.color = (i % 2 == 0) ? PrimaryColor : SecondaryColor;
                img.raycastTarget = false;

                // Deterministic spread across screen
                float fx = ((i * 0.381966f) % 1f);
                float fy = ((i * 0.618034f) % 1f);
                _motes[i] = new Mote
                {
                    Rect = rt,
                    Img = img,
                    X = fx,
                    Y = fy,
                    SpeedY = 0.018f + (i % 5) * 0.006f,
                    SwayAmp = 0.012f + (i % 4) * 0.005f,
                    SwayFreq = 0.7f + (i % 3) * 0.35f,
                    Phase = i * 1.37f,
                    BaseAlpha = img.color.a
                };
                rt.anchorMin = rt.anchorMax = new Vector2(fx, fy);
                rt.anchoredPosition = Vector2.zero;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || _motes == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            for (int i = 0; i < _motes.Length; i++)
            {
                ref Mote m = ref _motes[i];
                if (m.Rect == null) continue;
                m.Phase += dt * m.SwayFreq;
                m.Y += m.SpeedY * dt;
                if (m.Y > 1.04f) m.Y = -0.04f;
                float curX = Mathf.Clamp01(m.X + Mathf.Sin(m.Phase) * m.SwayAmp);
                m.Rect.anchorMin = m.Rect.anchorMax = new Vector2(curX, m.Y);
                m.Rect.anchoredPosition = Vector2.zero;

                float edgeFade = Mathf.Clamp01(Mathf.Min(m.Y * 5f, (1f - m.Y) * 5f));
                float twinkle = 0.55f + 0.45f * Mathf.Sin(m.Phase * 2.1f);
                Color c = m.Img.color;
                c.a = m.BaseAlpha * edgeFade * twinkle;
                m.Img.color = c;
            }
        }
    }
}
