using Game.Domain.Portrait;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// L0 靜態立繪：SpriteRenderer 顯示 art.stand，維持原始尺寸與姿態。
    /// 用法：PortraitResolver.Resolve(...) 的結果丟給 Show()。
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class StaticPortraitView : MonoBehaviour, IPortraitView
    {
        private SpriteRenderer _renderer;
        private ResolvedPortrait _current;
        private string _expression = "neutral";

        public ResolvedPortrait Current { get { return _current; } }
        public string Expression { get { return _expression; } }

        private void Awake()
        {
            EnsureRenderer();
        }

        private SpriteRenderer EnsureRenderer()
        {
            if (_renderer == null)
            {
                _renderer = GetComponent<SpriteRenderer>() ?? gameObject.AddComponent<SpriteRenderer>();
            }
            return _renderer;
        }

        public void Show(ResolvedPortrait portrait)
        {
            _current = portrait;
            string key = portrait != null && portrait.Art != null ? portrait.Art.Stand : null;
            AssetService assets = GameServices.Assets;
            if (assets == null)
            {
                Debug.LogWarning("[Portrait] GameServices 尚未就緒");
                return;
            }
            EnsureRenderer().sprite = assets.LoadSprite(key);
            _expression = "neutral";
        }

        public void SetExpression(string expr)
        {
            _expression = string.IsNullOrEmpty(expr) ? "neutral" : expr.Trim().ToLowerInvariant();
            SpriteRenderer sr = EnsureRenderer();
            if (_current?.Art == null || sr == null) return;
            AssetService assets = GameServices.Assets;
            if (assets == null || string.IsNullOrEmpty(_current.Art.Stand)) return;

            if (!string.Equals(_expression, "neutral", System.StringComparison.Ordinal))
            {
                int lastSlash = _current.Art.Stand.LastIndexOf('/');
                if (lastSlash > 0)
                {
                    string faceKey = _current.Art.Stand.Substring(0, lastSlash + 1) + "face_" + _expression;
                    Sprite faceSp = assets.LoadSprite(faceKey);
                    if (faceSp != null && faceSp != assets.Placeholder)
                    {
                        sr.sprite = faceSp;
                        return;
                    }
                }
            }
            sr.sprite = assets.LoadSprite(_current.Art.Stand);
        }

        public void PlayMotion(string motion, bool loop = false)
        {
            // 靜態圖維持原始幾何；角色動作需使用差分或模型資產。
        }

        public void LookAt(Vector2 screenPos)
        {
            // 靜態立繪不以整張移動模擬視線跟隨。
        }
    }
}
