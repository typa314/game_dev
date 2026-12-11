using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Game.Core;
using Game.Core.Assets;
using Game.Core.Localization;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Domain;
using Game.Domain.MasterData;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Tests
{
    [TestFixture]
    public sealed class LongTermContentExpansionTests
    {
        private static readonly string[] Core12 =
        {
            "char01_claire", "char02_luna", "char03_scarlet", "char04_elysia",
            "char05_rin", "char06_seraphina", "char07_kagura", "char08_yuki",
            "char09_chloe", "char10_mirai", "char18_sakura_miko", "char26_ayame_ninja"
        };

        private static readonly string[] NineAddedEncounterChars =
        {
            "char02_luna", "char03_scarlet", "char05_rin", "char06_seraphina",
            "char07_kagura", "char08_yuki", "char09_chloe", "char10_mirai", "char26_ayame_ninja"
        };

        private static readonly string[] RequiredVoiceLines =
        {
            "greeting", "tap_1", "tap_2", "idle",
            "battle_start", "battle_skill", "battle_win", "gacha_summon"
        };

        [Test]
        public void CONT08A_All50Characters_HaveExclusiveEncounters_And9CoreHaveDedicatedScripts()
        {
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            Assert.That(MasterDataValidator.Validate(master), Is.Empty);

            var coveredChars = new HashSet<string>(
                master.Encounters.Values.Where(e => !string.IsNullOrEmpty(e.Character)).Select(e => e.Character),
                StringComparer.Ordinal);

            foreach (string cid in master.Characters.Keys)
            {
                Assert.IsTrue(coveredChars.Contains(cid), $"角色缺少專屬巧遇事件: {cid}");
            }

            string storyRoot = Path.Combine(TestPaths.RepoRootDir(), "client", "Assets", "StreamingAssets", "Story");
            foreach (string cid in NineAddedEncounterChars)
            {
                int charEncCount = master.Encounters.Values.Count(e => e.Character == cid);
                Assert.GreaterOrEqual(charEncCount, 3, $"{cid} 應有 2 段系列巧遇 + 1 筆分級獎勵巧遇");
                string scriptPath = Path.Combine(storyRoot, $"encounter_{cid}.txt");
                Assert.IsTrue(File.Exists(scriptPath), $"缺少角色專屬巧遇劇本: {scriptPath}");
                var script = MiniScript.Parse(File.ReadAllText(scriptPath, Encoding.UTF8));
                Assert.IsTrue(StoryValidator.Validate(script, master).IsValid, $"巧遇劇本校驗失敗: {scriptPath}");
            }
        }

        [Test]
        public void CONT08C_All60CoreRouteChapters_HaveBgmExprSeVoice_AndCh5SafeR18Fallback()
        {
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            string storyDir = Path.Combine(TestPaths.DataDir(), "story");

            foreach (string cid in Core12)
            {
                string pfx = RouteScriptNames.Prefix(cid);
                for (int ch = 1; ch <= 5; ch++)
                {
                    string file = Path.Combine(storyDir, $"route_{pfx}_ch{ch}.txt");
                    Assert.IsTrue(File.Exists(file), $"缺少劇本: {file}");
                    string text = File.ReadAllText(file, Encoding.UTF8);
                    MiniScript script = MiniScript.Parse(text);
                    StoryValidationResult vr = StoryValidator.Validate(script, master);
                    Assert.IsTrue(vr.IsValid, $"{file} 校驗失敗: {string.Join("; ", vr.Errors)}");

                    var cmds = script.Nodes.Values
                        .SelectMany(n => n.Instructions)
                        .OfType<CommandInstruction>()
                        .Select(c => c.CommandName.ToLowerInvariant())
                        .ToList();

                    Assert.IsTrue(cmds.Contains("bgm"), $"{file} 缺少 command bgm");
                    Assert.IsTrue(cmds.Contains("expr"), $"{file} 缺少 command expr");
                    Assert.IsTrue(cmds.Contains("se"), $"{file} 缺少 command se");
                    Assert.IsTrue(cmds.Contains("voice"), $"{file} 缺少 command voice");
                    if (ch == 3 || ch == 5)
                    {
                        Assert.IsTrue(cmds.Contains("cg"), $"{file} 第 {ch} 章應包含 command cg");
                    }

                    if (ch == 5)
                    {
                        var r18Node = script.Nodes.Values.FirstOrDefault(n => n.Rating == Rating.R18);
                        Assert.IsNotNull(r18Node, $"{file} Ch.5 應具備 rating:R18 分支節點");
                        Assert.IsFalse(string.IsNullOrEmpty(r18Node.FallbackNode), $"{file} R18 節點缺少 fallback");
                        Assert.IsTrue(script.Nodes.ContainsKey(r18Node.FallbackNode), $"{file} fallback 節點不存在");

                        // G 政策陽性對照：進入 R18 節點時必須自動改走 Mild fallback
                        var runnerG = new MiniScriptRunner(text, new RatingPolicy(Rating.R18, Rating.G));
                        foreach (string cmdName in StoryCommandRegistry.SupportedCommands) runnerG.RegisterCommand(cmdName, _ => { });
                        runnerG.Start(r18Node.Name);
                        runnerG.Continue();
                        Assert.IsNotNull(runnerG.CurrentLine);
                        StringAssert.Contains("mild", runnerG.CurrentLine.LineId, $"{file} G 政策下未改走 Mild fallback");

                        // R18 政策對照：進入 R18 節點時正常播放 R18 台詞
                        var runnerR18 = new MiniScriptRunner(text, new RatingPolicy(Rating.R18, Rating.R18));
                        foreach (string cmdName in StoryCommandRegistry.SupportedCommands) runnerR18.RegisterCommand(cmdName, _ => { });
                        runnerR18.Start(r18Node.Name);
                        runnerR18.Continue();
                        Assert.IsNotNull(runnerR18.CurrentLine);
                        StringAssert.Contains("r18", runnerR18.CurrentLine.LineId, $"{file} R18 政策下未進入 R18 節點");
                    }
                }
            }
        }

        [Test]
        public void CONT09_All50DnaCharacters_AreActiveObtainableAndBackedByStreamingAssets()
        {
            string root = TestPaths.RepoRootDir();
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            Assert.AreEqual(50, master.Characters.Count, "MasterData 應完整包含 50 位角色");
            Assert.AreEqual(6, master.Banners.Count, "應包含 6 個有效卡池（含 Tier 2/3/4 特選池）");
            Assert.GreaterOrEqual(master.Costumes.Count, 100, "50 位角色應至少各有 2 套服裝");

            var dna = JArray.Parse(File.ReadAllText(Path.Combine(root, "presets", "characters_dna.json"), Encoding.UTF8));
            Assert.AreEqual(50, dna.Count);

            var allBannerChars = new HashSet<string>(
                master.Banners.Values.SelectMany(b => b.Pool.Values).SelectMany(list => list),
                StringComparer.Ordinal);

            var loc = new LocalizationService();
            loc.LoadFromDirectory(Path.Combine(root, "client", "Assets", "StreamingAssets", "Loc"));

            string streaming = Path.Combine(root, "client", "Assets", "StreamingAssets");
            foreach (JObject entry in dna)
            {
                string cid = entry["id"].ToString();
                Assert.IsTrue(master.Characters.ContainsKey(cid), $"缺少主資料角色: {cid}");
                Assert.IsTrue(allBannerChars.Contains(cid), $"角色未列入任何轉蛋卡池: {cid}");

                CharacterDef ch = master.Characters[cid];
                Assert.GreaterOrEqual(master.StagesOf(cid).Count, 2, $"{cid} 立繪階段不足");
                Assert.IsTrue(File.Exists(Path.Combine(streaming, "Portraits", cid + ".png")), $"缺少立繪: {cid}.png");
                Assert.IsTrue(File.Exists(Path.Combine(streaming, "Portraits", cid + "_bust.png")), $"缺少半身像: {cid}_bust.png");
                Assert.IsTrue(File.Exists(Path.Combine(streaming, "Battle", "Units", cid + ".png")), $"缺少戰鬥單位圖: {cid}.png");

                foreach (string lang in new[] { "zh-TW", "zh-CN", "en", "ja" })
                {
                    Assert.IsTrue(loc.Has($"char/{cid}.name", lang), $"缺少語系 {lang} 角色名: {cid}");
                    Assert.IsTrue(loc.Has($"skill/{ch.Battle.Skill.Id}.name", lang), $"缺少語系 {lang} 技能名: {ch.Battle.Skill.Id}");
                }

                for (int chapter = 1; chapter <= 5; chapter++)
                {
                    string routeFile = RouteScriptNames.FileName(cid, chapter, ch.StoryRoute);
                    Assert.IsTrue(File.Exists(Path.Combine(streaming, "Story", routeFile)), $"缺少路線劇本: {routeFile}");
                }
            }
        }

        [Test]
        public void CONT04_All12CoreCharacters_Have8Valid44100HzVoiceWavs_AndManifestCredit()
        {
            string voiceRoot = Path.Combine(TestPaths.RepoRootDir(), "client", "Assets", "StreamingAssets", "Audio", "Voice");
            foreach (string cid in Core12)
            {
                string charDir = Path.Combine(voiceRoot, cid);
                Assert.IsTrue(Directory.Exists(charDir), $"缺少角色語音目錄: {charDir}");

                string manifestPath = Path.Combine(charDir, "voice_manifest.json");
                Assert.IsTrue(File.Exists(manifestPath), $"缺少 voice_manifest.json: {cid}");
                JObject manifest = JObject.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                Assert.IsFalse(string.IsNullOrWhiteSpace(manifest["credit"]?.ToString()), $"{cid} voice_manifest 缺少 credit 授權署名");
                Assert.AreEqual(8, manifest["totalLines"]?.Value<int>(), $"{cid} 應有 8 條標準語音");

                foreach (string lineId in RequiredVoiceLines)
                {
                    string wavPath = Path.Combine(charDir, lineId + ".wav");
                    Assert.IsTrue(File.Exists(wavPath), $"缺少語音實檔: {wavPath}");
                    byte[] bytes = File.ReadAllBytes(wavPath);
                    Assert.Greater(bytes.Length, 44, $"WAV 過小: {wavPath}");
                    Assert.AreEqual("RIFF", Encoding.ASCII.GetString(bytes, 0, 4), wavPath);
                    Assert.AreEqual("WAVE", Encoding.ASCII.GetString(bytes, 8, 4), wavPath);
                    Assert.AreEqual(44100, BitConverter.ToInt32(bytes, 24), $"取樣率應為 44100Hz: {wavPath}");
                    Assert.AreEqual(16, BitConverter.ToInt16(bytes, 34), $"位元深度應為 16-bit: {wavPath}");
                }
            }
        }

        [Test]
        public void DLC_BaseManifest_RemainsZeroR18Leakage_After50CharExpansion()
        {
            string baseCsvPath = Path.Combine(TestPaths.RepoRootDir(), "client", "Assets", "StreamingAssets", "Manifests", "base_manifest.csv");
            Assert.IsTrue(File.Exists(baseCsvPath));
            var catalog = new AssetCatalog();
            catalog.LoadFromFile(baseCsvPath);
            Assert.GreaterOrEqual(catalog.Entries.Count, 550);

            var addrCatalog = new AddressablesCatalog { CatalogId = "catalog_base" };
            foreach (var entry in catalog.Entries.Values)
            {
                string grp = entry.Rating == Rating.R15
                    ? AddressablesCatalogAuditor.GroupContentR15
                    : AddressablesCatalogAuditor.GroupContentG;
                addrCatalog.AddEntry(new AddressablesEntry(entry.Key, entry.Source, grp, entry.Rating));
            }

            var report = AddressablesCatalogAuditor.AuditBaseCatalog(addrCatalog);
            Assert.IsTrue(report.IsValid, "Base Manifest 發現 R18 洩漏: " + string.Join("; ", report.Errors));
        }

#if UNITY_2021_1_OR_NEWER
        [Test]
        public void DEV10_StaticPortraitView_And_PortraitFactory_ResolveFaceExpr_AndFallbackSafely()
        {
            var policy = new RatingPolicy(Rating.G, Rating.G);
            var catalog = new AssetCatalog();
            catalog.LoadFromFile(Path.Combine(TestPaths.RepoRootDir(), "client", "Assets", "StreamingAssets", "asset_manifest.csv"));
            var assets = new Game.Unity.AssetService(policy, catalog);
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new TestSystemClock();
            var player = GameCore.NewPlayer(master, clock);
            var core = new GameCore(master, player, new SplitMix64Random(42UL), clock, policy);
            Game.Unity.GameServices.Install(core, null, assets, policy, new Game.Core.Platform.NullPlatformService(), null);

            var host = new UnityEngine.GameObject("TestStaticPortraitFaceExpr");
            try
            {
                var portrait = Game.Domain.Portrait.PortraitResolver.Resolve(master, player, policy, "char01_claire");
                // Formal Live2D model does not exist for char01_claire -> PortraitFactory must fall back to StaticPortraitView
                var view = Game.Unity.PortraitFactory.CreateOrAttach(host, portrait, useLive2d: true);
                Assert.IsInstanceOf<Game.Unity.StaticPortraitView>(view, "無正式角色 Live2D 模型時應安全退回 StaticPortraitView");

                var spView = (Game.Unity.StaticPortraitView)view;
                var sr = host.GetComponent<UnityEngine.SpriteRenderer>();
                UnityEngine.Sprite standSprite = sr.sprite;
                Assert.IsNotNull(standSprite);
                Assert.AreNotEqual(assets.Placeholder, standSprite, "char01_claire S1 stand 應載入實圖");

                spView.SetExpression("smile");
                Assert.AreEqual("smile", spView.Expression);
                Assert.IsNotNull(sr.sprite);
                Assert.AreNotEqual(standSprite, sr.sprite, "face_smile 應切換為表情差分圖");
                Assert.AreNotEqual(assets.Placeholder, sr.sprite);

                spView.SetExpression("neutral");
                Assert.AreEqual("neutral", spView.Expression);
                Assert.AreEqual(standSprite, sr.sprite, "切換回 neutral 應還原預設 stand 立繪");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                Game.Unity.GameServices.Clear();
            }
        }

        private sealed class TestSystemClock : IClock
        {
            public DateTime UtcNow => new DateTime(2026, 12, 2, 1, 0, 0, DateTimeKind.Utc);
            public DateTime LocalNow => UtcNow;
        }
#endif
    }
}
