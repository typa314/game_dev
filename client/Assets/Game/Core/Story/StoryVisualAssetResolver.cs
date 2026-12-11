using System;
using Game.Core.Assets;
using Game.Domain;
using Game.Domain.MasterData;

namespace Game.Core.Story
{
    public static class StoryVisualAssetResolver
    {
        public static AssetResolution Background(MasterDatabase master, RatingPolicy policy, AssetCatalog catalog,
            string sceneId, string variant, out string resolvedVariant)
        {
            resolvedVariant = variant;
            if (string.IsNullOrEmpty(sceneId)) return Denied(null, "EmptyScene");
            if (master?.Scenes == null || !master.Scenes.TryGetValue(sceneId, out var scene)) return Denied(null, "UnknownScene");
            if (policy == null || !policy.Allows(scene.Rating)) return Denied(null, "SceneRatingDisallowed");
            if (scene.Variants == null || scene.Variants.Count == 0) return Denied(null, "MissingSceneVariants");
            if (string.IsNullOrEmpty(resolvedVariant))
            {
                if (scene.Variants.ContainsKey("day")) resolvedVariant = "day";
                else if (scene.Variants.Count == 1)
                    foreach (var entry in scene.Variants) resolvedVariant = entry.Key;
                else return Denied(null, "UnspecifiedSceneVariant");
            }
            if (!scene.Variants.TryGetValue(resolvedVariant, out var key) || string.IsNullOrEmpty(key))
                return Denied(null, "MissingSceneVariant");
            return catalog != null ? catalog.Resolve(key, policy) : Denied(key, "MissingAssetCatalog");
        }

        public static AssetResolution Cg(AssetCatalog catalog, RatingPolicy policy, string cgId)
        {
            if (string.IsNullOrEmpty(cgId)) return Denied(null, "EmptyCg");
            string key = cgId.StartsWith("cg/", StringComparison.Ordinal) ? cgId : "cg/" + cgId;
            if (catalog == null) return Denied(key, "MissingAssetCatalog");
            if (policy == null) return Denied(key, "MissingRatingPolicy");
            var resolution = catalog.Resolve(key, policy);
            if (Gallery.GalleryService.IsPurchaseOnly(key) || Gallery.GalleryService.IsPurchaseOnly(resolution.Entry?.Source))
            {
                resolution.Allowed = false;
                resolution.IsPlaceholder = true;
                resolution.Reason = "PurchaseRequired";
            }
            return resolution;
        }

        private static AssetResolution Denied(string key, string reason)
        {
            return new AssetResolution { Key = key, Allowed = false, IsPlaceholder = true, Reason = reason };
        }
    }
}
