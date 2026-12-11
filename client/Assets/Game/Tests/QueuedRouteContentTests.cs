using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Domain;
using Game.Domain.Player;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class QueuedRouteContentTests
    {
        public static IEnumerable<TestCaseData> QueuedChapters()
        {
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            foreach (var character in master.Characters.Values)
            for (int chapter = 1; chapter <= CharacterRouteService.MaxChapters; chapter++)
            {
                bool existing = chapter == 1 && character.Id != "char26_ayame_ninja"
                    || character.Id == "char01_claire" && chapter <= 3;
                if (!existing)
                    yield return new TestCaseData(character.Id, character.StoryRoute, chapter)
                        .SetName($"QueuedRoute_{character.Id}_CH{chapter:00}");
            }
        }

        [TestCaseSource(nameof(QueuedChapters))]
        public void PackagedChapter_AllBranches_SaveReadback_Unlock_Recall(string charId, string route, int chapter)
        {
            string filename = $"{route}_ch{chapter}.txt";
            string root = TestPaths.RepoRootDir();
            string source = Path.Combine(root, "data", "story", filename);
            string packaged = Path.Combine(root, "client", "Assets", "StreamingAssets", "Story", filename);
            Assert.IsTrue(File.Exists(source), "Missing authored chapter: " + source);
            Assert.IsTrue(File.Exists(packaged), "Missing packaged chapter: " + packaged);
            CollectionAssert.AreEqual(File.ReadAllBytes(source), File.ReadAllBytes(packaged));
            var script = MiniScript.Parse(File.ReadAllText(packaged));
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            Assert.IsTrue(StoryValidator.Validate(script, master).IsValid);
            var textKeys = script.Nodes.Values.SelectMany(n => n.Instructions)
                .Select(i => i is LineInstruction l ? l.TextKey : i is OptionInstruction o ? o.TextKey : null)
                .Where(k => k != null).ToArray();
            Assert.GreaterOrEqual(textKeys.Length, 12, "Chapter needs a developed scene and two distinct resolutions.");
            foreach (string locale in new[] { "zh-TW", "en", "ja", "zh-CN" })
            {
                byte[] src = File.ReadAllBytes(Path.Combine(root, "data", "loc", locale, "strings.json"));
                byte[] pkg = File.ReadAllBytes(Path.Combine(root, "client", "Assets", "StreamingAssets", "Loc", locale, "strings.json"));
                CollectionAssert.AreEqual(src, pkg);
                var strings = JsonConvert.DeserializeObject<Dictionary<string, string>>(System.Text.Encoding.UTF8.GetString(pkg));
                foreach (string key in textKeys)
                    Assert.IsTrue(strings.TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value), locale + ":" + key);
            }
            for (int branch = 0; branch < 2; branch++)
            {
                var clock = new FakeClock(new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc));
                var core = new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(2601), clock,
                    new RatingPolicy(Rating.G, Rating.G));
                core.Player.Characters[charId] = new CharacterState();
                Assert.AreEqual(chapter == 1, core.IsRouteChapterUnlocked(charId, chapter), "Locked positive control.");
                core.AddAffection(charId, 100000);
                if (chapter > 1)
                {
                    Assert.IsFalse(core.IsRouteChapterUnlocked(charId, chapter), "Affection cannot skip prerequisite.");
                    for (int previous = 1; previous < chapter; previous++)
                        Assert.IsTrue(core.CompleteRouteChapter(charId, previous).Ok);
                }
                Assert.IsTrue(core.IsRouteChapterUnlocked(charId, chapter));
                var errors = new List<string>();
                MiniScriptRunner runner = new MiniScriptRunner(script, core.Rating);
                StoryPlaybackController Bind(MiniScriptRunner r, bool recall)
                {
                    var c = new StoryPlaybackController(r, core, recall);
                    StoryCommandRegistry.Register(r, core, new StoryPresenter(c), errors.Add, isRecallMode: recall);
                    return c;
                }
                var controller = Bind(runner, false);
                runner.Start("Start");
                int beforeAffection = core.Player.Char(charId).Affection;
                int choices = 0, lines = 0, steps = 0;
                while (!runner.IsEnded && steps++ < 100)
                {
                    if (runner.CurrentLine != null || runner.CurrentOptions.Count > 0)
                    {
                        var saves = new StorySaveService();
                        var slot = saves.Save("isolated", runner, "Start", scriptId: filename);
                        slot = SaveCodec.DecodeStorySlot(SaveCodec.EncodeStorySlot(slot));
                        int affection = core.Player.Char(charId).Affection;
                        var restored = new MiniScriptRunner(script, core.Rating);
                        controller = Bind(restored, false);
                        Assert.IsTrue(saves.ApplyToRunner(slot, restored, script));
                        Assert.AreEqual(runner.CurrentLine?.LineId, restored.CurrentLine?.LineId);
                        CollectionAssert.AreEqual(runner.CurrentOptions.Select(o => o.TextKey), restored.CurrentOptions.Select(o => o.TextKey));
                        Assert.AreEqual(affection, core.Player.Char(charId).Affection, "Load cannot rerun rewards.");
                        runner = restored;
                    }
                    if (runner.CurrentOptions.Count > 0) { choices++; controller.Choose(branch); }
                    else { if (runner.CurrentLine != null) lines++; controller.Advance(); }
                }
                Assert.IsTrue(runner.IsEnded, "Branch must terminate.");
                Assert.AreEqual(1, choices);
                Assert.GreaterOrEqual(lines, 8);
                Assert.Greater(core.Player.Char(charId).Affection, beforeAffection, "Reward positive control.");
                string flag = $"{route}_ch{chapter}_choice";
                Assert.AreEqual(branch + 1, Convert.ToInt32(runner.Variables[flag]));
                if (chapter == 5)
                    Assert.IsTrue(core.Player.Endings.ContainsKey(route + (branch == 0 ? "_good" : "_normal")), "Final chapter must record its distinct ending.");
                Assert.IsTrue(core.CompleteRouteChapter(charId, chapter).Ok);
                Assert.IsTrue(core.Player.Story.CompletedChapters.Contains(CharacterRouteService.GetChapterKey(charId, chapter)));
                string profile = JsonConvert.SerializeObject(core.Player);
                var recallRunner = new MiniScriptRunner(script, core.Rating);
                var recall = Bind(recallRunner, true);
                recallRunner.Start("Start");
                steps = 0;
                while (!recallRunner.IsEnded && steps++ < 100)
                    if (recallRunner.CurrentOptions.Count > 0) recall.Choose(1 - branch); else recall.Advance();
                Assert.IsTrue(recallRunner.IsEnded);
                Assert.AreEqual(profile, JsonConvert.SerializeObject(core.Player), "Recall must preserve the entire profile.");
                Assert.IsEmpty(errors);
                TestContext.WriteLine($"packaged={filename}; branch={branch}; lines={lines}; saves=JSON-readback-at-every-yield; reward_active=true; recall_profile_unchanged=true");
            }
        }
    }
}
