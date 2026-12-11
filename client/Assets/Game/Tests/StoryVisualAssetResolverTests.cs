using System.Collections.Generic;
using Game.Core.Assets;
using Game.Core.Story;
using Game.Domain;
using Game.Domain.MasterData;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class StoryVisualAssetResolverTests
    {
        private MasterDatabase _master;
        private AssetCatalog _catalog;
        private RatingPolicy _policy;

        [SetUp]
        public void SetUp()
        {
            _master = new MasterDatabase();
            _master.Scenes["cafe"] = new SceneDef
            {
                Id = "cafe", Rating = Rating.G,
                Variants = new Dictionary<string, string> { ["day"] = "scene/cafe/day", ["night"] = "scene/cafe/night" }
            };
            _catalog = new AssetCatalog();
            _catalog.LoadFromCsv(@"key,source,rating,status,note
scene/cafe/day,isolated/day.png,G,draft,
scene/cafe/night,isolated/night.png,R15,draft,
cg/cg_unlabelled,isolated/secret.png,R18,draft,
cg/cg_named_r18,isolated/public.png,G,draft,
");
            _policy = new RatingPolicy(Rating.R18, Rating.R18);
        }

        [TestCase(null, "day", "scene/cafe/day")]
        [TestCase("night", "night", "scene/cafe/night")]
        public void Background_UsesOnlyDeclaredVariantKeys(string requested, string expectedVariant, string expectedKey)
        {
            var result = StoryVisualAssetResolver.Background(_master, _policy, _catalog, "cafe", requested, out string variant);
            Assert.IsTrue(result.Allowed, result.Reason);
            Assert.AreEqual(expectedKey, result.Key);
            Assert.AreEqual(expectedVariant, variant);
        }

        [TestCase("cafe", "missing", "MissingSceneVariant")]
        [TestCase("unknown", "day", "UnknownScene")]
        [TestCase("scene/cafe/day", null, "UnknownScene")]
        public void Background_MissingMapping_DoesNotGuessAnotherAsset(string scene, string requested, string reason)
        {
            var result = StoryVisualAssetResolver.Background(_master, _policy, _catalog, scene, requested, out _);
            Assert.IsFalse(result.Allowed);
            Assert.AreEqual(reason, result.Reason);
            Assert.IsNull(result.Key);
        }

        [Test]
        public void Background_WithoutDay_RequiresAUniqueDeclaredVariant()
        {
            var scene = _master.Scenes["cafe"];
            scene.Variants.Remove("day");
            Assert.IsTrue(StoryVisualAssetResolver.Background(_master, _policy, _catalog, "cafe", null, out string variant).Allowed);
            Assert.AreEqual("night", variant);
            scene.Variants["dusk"] = "scene/cafe/dusk";
            var ambiguous = StoryVisualAssetResolver.Background(_master, _policy, _catalog, "cafe", null, out _);
            Assert.IsFalse(ambiguous.Allowed);
            Assert.AreEqual("UnspecifiedSceneVariant", ambiguous.Reason);
        }

        [Test]
        public void Background_RequiresBothSceneAndAssetRating()
        {
            var g = new RatingPolicy(Rating.R18, Rating.G);
            Assert.IsTrue(StoryVisualAssetResolver.Background(_master, g, _catalog, "cafe", "day", out _).Allowed,
                "Positive control: the declared G scene and asset are allowed.");
            Assert.AreEqual("RatingDisallowed", StoryVisualAssetResolver.Background(_master, g, _catalog, "cafe", "night", out _).Reason);
            _master.Scenes["cafe"].Rating = Rating.R18;
            Assert.AreEqual("SceneRatingDisallowed", StoryVisualAssetResolver.Background(_master, g, _catalog, "cafe", "day", out _).Reason);
        }

        [Test]
        public void Cg_UsesManifestRating_InsteadOfFilenameHeuristics()
        {
            var g = new RatingPolicy(Rating.R18, Rating.G);
            Assert.IsFalse(StoryVisualAssetResolver.Cg(_catalog, g, "cg_unlabelled").Allowed);
            Assert.IsTrue(StoryVisualAssetResolver.Cg(_catalog, _policy, "cg_unlabelled").Allowed);
            var publicCg = StoryVisualAssetResolver.Cg(_catalog, g, "cg/cg_named_r18");
            Assert.IsTrue(publicCg.Allowed);
            Assert.AreEqual("cg/cg_named_r18", publicCg.Key);
            Assert.AreEqual(Rating.G, publicCg.Entry.Rating);
            Assert.AreEqual("NotFoundInManifest", StoryVisualAssetResolver.Cg(_catalog, g, "unknown").Reason);
        }

        [Test]
        public void MissingCatalogOrPolicy_DoesNotAuthorizeLoading()
        {
            Assert.IsFalse(StoryVisualAssetResolver.Cg(null, _policy, "cg_unlabelled").Allowed);
            Assert.IsFalse(StoryVisualAssetResolver.Cg(_catalog, null, "cg_unlabelled").Allowed);
            Assert.IsFalse(StoryVisualAssetResolver.Background(_master, _policy, null, "cafe", "day", out _).Allowed);
            Assert.IsFalse(StoryVisualAssetResolver.Background(_master, null, _catalog, "cafe", "day", out _).Allowed);
        }
    }
}
