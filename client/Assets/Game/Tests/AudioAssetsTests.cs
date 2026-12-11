using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Game.Core;
using Game.Core.Assets;
using Game.Domain;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Tests
{
    [TestFixture]
    public sealed class AudioAssetsTests
    {
        private static string StreamingAudioDir()
        {
            return Path.Combine(TestPaths.RepoRootDir(), "client", "Assets", "StreamingAssets", "Audio");
        }

        [Test]
        public void AssetCatalog_TryGet_And_IsPlaceholder_WorkDeterministically()
        {
            var catalog = new AssetCatalog();
            catalog.LoadFromCsv(
                "key,source,rating,status,note\n" +
                "char/c1/s1,path/a.png,G,draft,ok\n" +
                "char/c1/ph,path/b.png,R18,PLACEHOLDER,stub\n");

            Assert.IsFalse(catalog.TryGet(null, out var nullEntry));
            Assert.IsNull(nullEntry);
            Assert.IsFalse(catalog.TryGet(string.Empty, out var emptyEntry));
            Assert.IsNull(emptyEntry);
            Assert.IsFalse(catalog.TryGet("missing/key", out var missingEntry));
            Assert.IsNull(missingEntry);

            Assert.IsTrue(catalog.TryGet("char/c1/s1", out var e1));
            Assert.AreEqual(Rating.G, e1.Rating);
            Assert.IsFalse(e1.IsPlaceholder);

            Assert.IsTrue(catalog.TryGet("char/c1/ph", out var e2));
            Assert.AreEqual(Rating.R18, e2.Rating);
            Assert.IsTrue(e2.IsPlaceholder);
        }

        [Test]
        public void PackagedAudio_CoversAllMasterBgmKeys_AndCoreBattleUiSe_WithValidWavHeaders()
        {
            string audioRoot = StreamingAudioDir();
            string bgmDir = Path.Combine(audioRoot, "Bgm");
            string seDir = Path.Combine(audioRoot, "SE");

            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var requiredBgm = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "bgm/title_01",
                "bgm/story_calm"
            };
            foreach (var scene in master.Scenes.Values)
            {
                if (!string.IsNullOrEmpty(scene.Bgm)) requiredBgm.Add(scene.Bgm);
            }
            foreach (var stage in master.Stages.Values)
            {
                if (!string.IsNullOrEmpty(stage.Bgm)) requiredBgm.Add(stage.Bgm);
            }

            foreach (string key in requiredBgm)
            {
                string clean = key.StartsWith("bgm/", StringComparison.OrdinalIgnoreCase) ? key.Substring(4) : key;
                string wavPath = Path.Combine(bgmDir, clean + ".wav");
                Assert.IsTrue(File.Exists(wavPath), $"缺少主資料或系統 BGM 實檔: {wavPath} (key={key})");
                AssertValidPcm16Wav(wavPath);
            }

            string[] requiredSe =
            {
                "battle_start", "battle_deploy", "battle_skill", "battle_alert",
                "battle_win", "battle_lose", "battle_hit", "battle_cannon",
                "battle_upgrade", "ui_click", "ui_confirm", "ui_cancel", "gacha_pull"
            };
            foreach (string seName in requiredSe)
            {
                string wavPath = Path.Combine(seDir, seName + ".wav");
                Assert.IsTrue(File.Exists(wavPath), $"缺少核心 SE 實檔: {wavPath}");
                AssertValidPcm16Wav(wavPath);
            }
        }

        [Test]
        public void PackagedAudioManifest_MatchesDiskSha256_ForAllGeneratedAssets()
        {
            string audioRoot = StreamingAudioDir();
            string manifestPath = Path.Combine(audioRoot, "audio_manifest.json");
            Assert.IsTrue(File.Exists(manifestPath), "缺少 audio_manifest.json");

            JObject doc = JObject.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            VerifyManifestSection(Path.Combine(audioRoot, "Bgm"), (JArray)doc["bgm"], expectedMinCount: 6);
            VerifyManifestSection(Path.Combine(audioRoot, "SE"), (JArray)doc["se"], expectedMinCount: 13);
        }

        private static void VerifyManifestSection(string dir, JArray entries, int expectedMinCount)
        {
            Assert.IsNotNull(entries);
            Assert.GreaterOrEqual(entries.Count, expectedMinCount);
            foreach (JToken token in entries)
            {
                string file = token["file"]?.ToString();
                string expectedHash = token["sha256"]?.ToString();
                string fullPath = Path.Combine(dir, file);
                Assert.IsTrue(File.Exists(fullPath), $"Manifest 指向的音檔不存在: {fullPath}");
                string actualHash = ComputeSha256(fullPath);
                Assert.AreEqual(expectedHash, actualHash, $"音檔雜湊不一致: {fullPath}");
            }
        }

        private static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void AssertValidPcm16Wav(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Assert.Greater(bytes.Length, 44, $"WAV 過小: {path}");
            Assert.AreEqual("RIFF", Encoding.ASCII.GetString(bytes, 0, 4), path);
            Assert.AreEqual("WAVE", Encoding.ASCII.GetString(bytes, 8, 4), path);
            int channels = BitConverter.ToInt16(bytes, 22);
            int sampleRate = BitConverter.ToInt32(bytes, 24);
            int bitsPerSample = BitConverter.ToInt16(bytes, 34);
            Assert.Greater(channels, 0, path);
            Assert.AreEqual(44100, sampleRate, path);
            Assert.AreEqual(16, bitsPerSample, path);

            int pos = 12;
            bool foundData = false;
            while (pos < bytes.Length - 8)
            {
                string chunkId = Encoding.ASCII.GetString(bytes, pos, 4);
                int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
                if (chunkId == "data")
                {
                    Assert.Greater(chunkSize, 0, path);
                    foundData = true;
                    break;
                }
                pos += 8 + chunkSize;
            }
            Assert.IsTrue(foundData, $"WAV 缺少 data 區塊: {path}");
        }
    }
}
