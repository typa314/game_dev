using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 大廳底座與對話氣泡的環境動畫。
    /// 靜態人物立繪保持原始尺寸、位置與旋轉，不以整張變形模擬角色動作。
    /// </summary>
    [DisallowMultipleComponent]
    public class LobbyDynamicPortrait : MonoBehaviour
    {
        [Header("全息科技底座 (Holo Pedestal)")]
        [SerializeField] private RectTransform _pedestalRt;
        [SerializeField] private Image _pedestalImage;
        [SerializeField] private float _pedestalRotateSpeed = 10f;

        [Header("對話氣泡懸浮 (Speech Bubble)")]
        [SerializeField] private RectTransform _speechBubbleRt;

        // 內部基礎變數
        private Vector2 _baseBubblePosition;
        private bool _isInitialized;

        // 運行時狀態
        private float _time;

        private void Awake()
        {
            EnsureInitialized();
        }

        public void Initialize(RectTransform charRt, RectTransform pedestalRt = null, Image pedestalImg = null, RectTransform bubbleRt = null)
        {
            // 保留既有呼叫介面；人物 RectTransform 不參與環境動畫。
            _pedestalRt = pedestalRt;
            _pedestalImage = pedestalImg;
            _speechBubbleRt = bubbleRt;

            if (_speechBubbleRt != null)
            {
                _baseBubblePosition = _speechBubbleRt.anchoredPosition;
            }

            _isInitialized = true;
        }

        private void EnsureInitialized()
        {
            if (_isInitialized) return;
            if (_speechBubbleRt != null)
            {
                _baseBubblePosition = _speechBubbleRt.anchoredPosition;
            }
            _isInitialized = true;
        }

        /// <summary>
        /// 手動推進時間（供單元測試與離線渲染驗證）。
        /// </summary>
        public void SimulateTick(float deltaTime)
        {
            UpdateMotion(deltaTime);
        }

        private void Update()
        {
            UpdateMotion(Time.deltaTime);
        }

        private void UpdateMotion(float dt)
        {
            if (!_isInitialized) EnsureInitialized();
            _time += dt;

            // 全息底座動態旋轉與微光脈衝 (Hologram Pedestal Animation)
            if (_pedestalRt != null)
            {
                _pedestalRt.Rotate(0f, 0f, _pedestalRotateSpeed * dt);
            }

            if (_pedestalImage != null)
            {
                float pulseAlpha = 0.50f + 0.22f * Mathf.Sin(_time * 2.2f);
                Color c = _pedestalImage.color;
                _pedestalImage.color = new Color(c.r, c.g, c.b, pulseAlpha);
            }

            // 對話氣泡溫柔懸浮 (Floating Speech Bubble)
            if (_speechBubbleRt != null && _speechBubbleRt.gameObject.activeInHierarchy)
            {
                float bubbleBob = Mathf.Sin(_time * 2.5f) * 3.0f;
                _speechBubbleRt.anchoredPosition = _baseBubblePosition + new Vector2(0f, bubbleBob);
            }
        }

        private void OnDisable()
        {
            ResetToBase();
        }

        public void ResetToBase()
        {
            if (_speechBubbleRt != null)
            {
                _speechBubbleRt.anchoredPosition = _baseBubblePosition;
            }
        }
    }
}
