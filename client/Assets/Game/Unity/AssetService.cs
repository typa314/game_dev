using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.Core.Assets;
using Game.Domain;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 以邏輯 key 取得資產（design/03 §4、design/15 §1）。key 例：char/char01_claire/portrait/ps_char01_s1/stand
    /// 目前實作：Resources.Load<Sprite>("Content/" + key)；找不到時回傳灰色 placeholder，不讓遊戲當掉。
    /// 整合 AssetCatalog 執行第二層分級過濾防線。
    /// </summary>
    public sealed class AssetService
    {
        private const string ResourcesRoot = "Content/";

        private readonly RatingPolicy _rating;
        private readonly AssetCatalog _catalog;
        private readonly Dictionary<string, Sprite> _cache = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, Sprite> _streamingCache = new Dictionary<string, Sprite>();
        private readonly HashSet<string> _warned = new HashSet<string>();
        private Sprite _placeholder;

        private static readonly Dictionary<string, Sprite> _sharedStreamingCache = new Dictionary<string, Sprite>();
        private static readonly HashSet<string> _sharedWarned = new HashSet<string>();

        public AssetService(RatingPolicy rating, AssetCatalog catalog = null)
        {
            _rating = rating ?? throw new ArgumentNullException(nameof(rating));
            _catalog = catalog;
        }

        public RatingPolicy Rating => _rating;
        public AssetCatalog Catalog => _catalog;

        /// <summary>載入 Sprite；key 為 null/空字串或找不到時回傳 placeholder（每個 key 只警告一次）。</summary>
        public Sprite LoadSprite(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                WarnOnce("(empty)", "[Asset] 空的資產 key（主資料尚未填美術），使用 placeholder");
                return Placeholder;
            }

            if (Game.Core.Gallery.GalleryService.IsPurchaseOnly(key)) return Placeholder;
            string logicalKey = key.Trim().Replace('\\', '/').TrimStart('/');
            while (logicalKey.StartsWith("./", StringComparison.Ordinal)) logicalKey = logicalKey.Substring(2);
            if (logicalKey.StartsWith("cg/", StringComparison.OrdinalIgnoreCase))
            {
                if (_catalog == null || !_catalog.TryGet(key, out var entry)
                    || Game.Core.Gallery.GalleryService.IsPurchaseOnly(entry?.Source))
                    return Placeholder;
            }

            // 第二層執行期分級防線：若 Catalog 存在且分級不允許，立即退回 Placeholder
            if (_catalog != null)
            {
                var resolve = _catalog.Resolve(key, _rating);
                if (!resolve.Allowed)
                {
                    WarnOnce(key, $"[Asset] 資產分級不允許：{key}（政策：{_rating.Effective}，原因：{resolve.Reason}），使用 placeholder");
                    return Placeholder;
                }
                if (resolve.IsPlaceholder) return Placeholder;
            }

            Sprite s;
            if (_cache.TryGetValue(key, out s)) return s;
            s = Resources.Load<Sprite>(ResourcesRoot + key);
            if (s == null)
            {
                s = TryLoadStreamingSpriteForKey(key);
            }
            if (s == null)
            {
                WarnOnce(key, "[Asset] 找不到資產 key：" + key + "，使用 placeholder");
                s = Placeholder;
            }
            _cache[key] = s;
            return s;
        }

        private Sprite TryLoadStreamingSpriteForKey(string key)
        {
            IReadOnlyList<string> candidates = MapKeyToStreamingCandidates(key, out Vector2 pivot);
            if (candidates == null || candidates.Count == 0) return null;
            return LoadStreamingSpriteFromPaths("key:" + key, candidates, pivot, "[Asset]");
        }

        /// <summary>
        /// DEV-13 (implemented_unverified): 將邏輯資產 key（design/15 §1）映射為 StreamingAssets 候選路徑。
        /// </summary>
        public static IReadOnlyList<string> MapKeyToStreamingCandidates(string key, out Vector2 pivot)
        {
            pivot = new Vector2(0.5f, 0.5f);
            if (string.IsNullOrEmpty(key)) return Array.Empty<string>();

            string norm = key.Replace('\\', '/').TrimStart('/');
            var list = new List<string>(6);

            if (norm.StartsWith("char/", StringComparison.Ordinal))
            {
                string[] parts = norm.Split('/');
                if (parts.Length >= 5 && string.Equals(parts[2], "portrait", StringComparison.Ordinal))
                {
                    string charId = parts[1];
                    string stageOrCos = parts[3];
                    string part = parts[4];
                    bool isCustomCostume = stageOrCos.StartsWith("cos_", StringComparison.Ordinal)
                        && !stageOrCos.EndsWith("_default", StringComparison.Ordinal)
                        && !string.Equals(stageOrCos, "cos_char10_beret_dress", StringComparison.Ordinal);

                    if (string.Equals(part, "bust", StringComparison.Ordinal))
                    {
                        if (isCustomCostume)
                        {
                            list.Add($"Portraits/{charId}_{stageOrCos}_bust.png");
                            list.Add($"Portraits/{charId}_outfit2.png");
                        }
                        list.Add($"Portraits/{charId}_bust.png");
                        list.Add($"Portraits/{charId}.png");
                        if (string.Equals(charId, "char18_sakura_miko", StringComparison.Ordinal))
                        {
                            list.Add("Portraits/char18_sakura_bust.png");
                            list.Add("Portraits/char18_sakura.png");
                        }
                    }
                    else if (string.Equals(part, "stand", StringComparison.Ordinal))
                    {
                        pivot = new Vector2(0.5f, 0f);
                        if (stageOrCos.EndsWith("_s2", StringComparison.Ordinal))
                        {
                            list.Add($"Portraits/{charId}_s2.png");
                            list.Add($"Portraits/{charId}.png");
                        }
                        else if (stageOrCos.EndsWith("_s3", StringComparison.Ordinal))
                        {
                            list.Add($"Portraits/{charId}_s3.png");
                            list.Add($"Portraits/{charId}.png");
                        }
                        else if (stageOrCos.EndsWith("_s1", StringComparison.Ordinal))
                        {
                            list.Add($"Portraits/{charId}_s1.png");
                            list.Add($"Portraits/{charId}.png");
                        }
                        else if (isCustomCostume)
                        {
                            list.Add($"Portraits/{charId}_{stageOrCos}.png");
                            list.Add($"Portraits/{charId}_outfit2.png");
                            list.Add($"Portraits/{charId}.png");
                        }
                        else
                        {
                            list.Add($"Portraits/{charId}_s1.png");
                            list.Add($"Portraits/{charId}.png");
                        }
                        if (string.Equals(charId, "char18_sakura_miko", StringComparison.Ordinal))
                        {
                            list.Add("Portraits/char18_sakura.png");
                        }
                    }
                    else if (part.StartsWith("face_", StringComparison.Ordinal))
                    {
                        pivot = new Vector2(0.5f, 0f);
                        list.Add($"Portraits/{charId}_{stageOrCos}_{part}.png");
                        list.Add($"Portraits/{charId}_{part}.png");
                    }
                }
            }
            else if (norm.StartsWith("scene/", StringComparison.Ordinal))
            {
                string[] parts = norm.Split('/');
                string sceneName = parts.Length > 1 ? parts[1] : string.Empty;
                string variant = parts.Length > 2 ? parts[2] : "day";
                string shortName = sceneName.StartsWith("scene_", StringComparison.Ordinal) ? sceneName.Substring("scene_".Length) : sceneName;
                bool isNight = string.Equals(variant, "night", StringComparison.OrdinalIgnoreCase);

                if (string.Equals(shortName, "lobby_default", StringComparison.Ordinal))
                {
                    if (isNight) list.Add("Backgrounds/lobby_night.png");
                    list.Add("Backgrounds/lobby_default.png");
                }
                else if (string.Equals(shortName, "cafe", StringComparison.Ordinal))
                {
                    if (isNight) list.Add("Backgrounds/scene_cafe_night.png");
                    list.Add("Backgrounds/scene_cafe.png");
                }
                else if (!string.IsNullOrEmpty(shortName))
                {
                    list.Add($"Backgrounds/{shortName}_{variant}.png");
                    list.Add($"Backgrounds/scene_{shortName}_{variant}.png");
                    list.Add($"Backgrounds/{shortName}.png");
                    list.Add($"Backgrounds/scene_{shortName}.png");
                }
            }
            else if (norm.StartsWith("cg/", StringComparison.Ordinal))
            {
                string cgId = norm.Substring("cg/".Length);
                if (!string.IsNullOrEmpty(cgId)) list.Add($"CG/{cgId}.png");
            }
            else if (norm.StartsWith("battle/bg/", StringComparison.Ordinal))
            {
                string bgId = norm.Substring("battle/bg/".Length);
                if (!string.IsNullOrEmpty(bgId)) list.Add($"Battle/Backgrounds/{bgId}.png");
            }
            else if (norm.StartsWith("spot/", StringComparison.Ordinal))
            {
                string spotId = norm.Substring("spot/".Length);
                if (!string.IsNullOrEmpty(spotId)) list.Add($"Backgrounds/{spotId}.png");
            }
            else if (norm.StartsWith("banner/", StringComparison.Ordinal))
            {
                string bannerId = norm.Substring("banner/".Length);
                if (!string.IsNullOrEmpty(bannerId)) list.Add($"Banners/{bannerId}.png");
            }
            else if (norm.StartsWith("enemy/", StringComparison.Ordinal))
            {
                string rest = norm.Substring("enemy/".Length);
                string enemyId = rest.Split('/')[0];
                if (!string.IsNullOrEmpty(enemyId)) list.Add($"Battle/Units/{enemyId}.png");
            }
            else if (norm.StartsWith("ui/icon/", StringComparison.Ordinal))
            {
                string iconId = norm.Substring("ui/icon/".Length);
                if (!string.IsNullOrEmpty(iconId)) list.Add($"UI/Icons/{iconId}.png");
            }
            else if (norm.StartsWith("ui/bg/", StringComparison.Ordinal))
            {
                string bgId = norm.Substring("ui/bg/".Length);
                if (!string.IsNullOrEmpty(bgId))
                {
                    list.Add($"Backgrounds/{bgId}_bg.png");
                    list.Add($"Backgrounds/{bgId}.png");
                }
            }

            if (!norm.Contains("\0") && !norm.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(norm + ".png");
            }
            return list;
        }

        /// <summary>
        /// 從 StreamingAssets 載入圖片並建立 Sprite 快取（供 UI 統一存取，零重複 IO 負擔）。
        /// relativePath 例："Portraits/char01_claire.png" 或 "UI/Icons/icon_gem.png"
        /// </summary>
        public Sprite LoadStreamingSprite(string relativePath, Vector2 pivot, string logPrefix = "[Asset]")
        {
            if (string.IsNullOrEmpty(relativePath)) return null;
            return LoadStreamingSpriteFromPaths(relativePath, new[] { relativePath }, pivot, logPrefix);
        }

        /// <summary>
        /// 依候選路徑清單載入第一個存在的 StreamingAssets 圖片並快取 (以 cacheKey + pivot 作為唯一鍵)。
        /// </summary>
        public Sprite LoadStreamingSpriteFromPaths(
            string cacheKey,
            IReadOnlyList<string> candidatePaths,
            Vector2 pivot,
            string logPrefix = "[Asset]")
        {
            return LoadStreamingFromPathsCore(_streamingCache, _warned, cacheKey, candidatePaths, pivot, logPrefix);
        }

        /// <summary>
        /// 全域統一 StreamingAssets Sprite 入口：優先使用 GameServices.Assets 實例快取，
        /// 若在獨立測試環境尚未安裝 GameServices.Assets，則自動共用靜態 _sharedStreamingCache。
        /// </summary>
        public static Sprite ResolveStreamingSprite(
            string cacheKey,
            IReadOnlyList<string> candidatePaths,
            Vector2 pivot,
            string logPrefix = "[Asset]")
        {
            if (GameServices.Assets != null)
            {
                return GameServices.Assets.LoadStreamingSpriteFromPaths(cacheKey, candidatePaths, pivot, logPrefix);
            }
            return LoadStreamingFromPathsCore(_sharedStreamingCache, _sharedWarned, cacheKey, candidatePaths, pivot, logPrefix);
        }

        public static void ClearSharedStreamingCache()
        {
            ClearSpriteDictionary(_sharedStreamingCache, _sharedWarned);
        }

        public void ClearCache()
        {
            // _cache 存放 Resources.Load<Sprite> 專案資產與 _placeholder 引用；專案資產不可使用 Destroy 銷毀，僅清除快取索引。
            _cache.Clear();
            ClearSpriteDictionary(_streamingCache, _warned);
            if (_placeholder != null)
            {
                DestroySpriteAndTexture(_placeholder);
                _placeholder = null;
            }
        }

        private static Sprite LoadStreamingFromPathsCore(
            Dictionary<string, Sprite> cache,
            HashSet<string> warned,
            string cacheKey,
            IReadOnlyList<string> candidatePaths,
            Vector2 pivot,
            string logPrefix)
        {
            if (string.IsNullOrEmpty(cacheKey) || candidatePaths == null || candidatePaths.Count == 0) return null;
            string scopedKey = $"{cacheKey}@{pivot.x.ToString("R", CultureInfo.InvariantCulture)},{pivot.y.ToString("R", CultureInfo.InvariantCulture)}";
            if (cache.TryGetValue(scopedKey, out var cached) && cached != null)
            {
                return cached;
            }

            try
            {
                string streamingRoot = Application.streamingAssetsPath;
                for (int i = 0; i < candidatePaths.Count; i++)
                {
                    string candidate = candidatePaths[i];
                    if (string.IsNullOrEmpty(candidate)) continue;
                    string fullPath = Path.IsPathRooted(candidate)
                        ? candidate
                        : Path.Combine(streamingRoot, candidate);

                    if (File.Exists(fullPath))
                    {
                        byte[] data = File.ReadAllBytes(fullPath);
                        Texture2D tex = null;
                        try
                        {
                            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                            if (tex.LoadImage(data))
                            {
                                var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, 100f);
                                if (sp != null)
                                {
                                    cache[scopedKey] = sp;
                                    tex = null;
                                    return sp;
                                }
                            }
                        }
                        finally
                        {
                            if (tex != null) DestroyUnityObject(tex);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                string prefix = string.IsNullOrEmpty(logPrefix) ? "[Asset]" : logPrefix;
                if (warned.Add(scopedKey))
                {
                    Debug.LogWarning($"{prefix} 載入 StreamingAssets 失敗 ({cacheKey})：{ex.Message}");
                }
            }
            return null;
        }

        private static void ClearSpriteDictionary(
            Dictionary<string, Sprite> cache,
            HashSet<string> warned)
        {
            foreach (var kvp in cache)
            {
                DestroySpriteAndTexture(kvp.Value);
            }
            cache.Clear();
            warned.Clear();
        }

        private static void DestroySpriteAndTexture(Sprite sprite)
        {
            if (sprite == null) return;
            Texture2D tex = sprite.texture;
            DestroyUnityObject(sprite);
            if (tex != null)
            {
                DestroyUnityObject(tex);
            }
        }

        private static void DestroyUnityObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(obj);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        /// <summary>灰色剪影 placeholder（64x128，pivot 在腳底中央）。</summary>
        public Sprite Placeholder
        {
            get
            {
                if (_placeholder == null) _placeholder = CreatePlaceholder();
                return _placeholder;
            }
        }

        private void WarnOnce(string key, string message)
        {
            if (_warned.Add(key)) Debug.LogWarning(message);
        }

        private static Sprite CreatePlaceholder()
        {
            const int w = 64, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            var gray = new Color32(128, 128, 128, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = gray;
            tex.SetPixels32(pixels);
            tex.Apply();
            tex.name = "placeholder";
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0f), 64f);
        }
    }
}
