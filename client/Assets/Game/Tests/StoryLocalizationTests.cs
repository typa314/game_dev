using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Core.Localization;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Domain;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class StoryLocalizationTests
    {
        [Test]
        public void ReplacingLocalization_UnsubscribesOldService_WithoutAdvancingOrChangingProfile()
        {
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var core = new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(3), clock, new RatingPolicy(Rating.G, Rating.G));
            var oldService = new LocalizationService();
            var newService = new LocalizationService();
            oldService.LoadLocale("zh-TW", new Dictionary<string, string> { ["line"] = "Old", ["ui.story.narrator"] = "Narrator" });
            oldService.LoadLocale("en", new Dictionary<string, string> { ["line"] = "Old English", ["ui.story.narrator"] = "Narrator" });
            newService.LoadLocale("zh-TW", new Dictionary<string, string> { ["line"] = "New", ["ui.story.narrator"] = "Narrator" });
            newService.LoadLocale("en", new Dictionary<string, string> { ["line"] = "New English", ["ui.story.narrator"] = "Narrator" });
            var runner = new MiniScriptRunner("[node Start]\ncommand give gold 7\nline current Narrator loc:line\nline next Narrator Next\nend");
            var presenter = new StoryPresenter(new StoryPlaybackController(runner, core), oldService);
            StoryCommandRegistry.Register(runner, core, presenter);
            var view = new View();
            presenter.AttachView(view);
            long gold = core.Player.ItemCount("gold");
            presenter.Start();
            Assert.AreEqual(gold + 7, core.Player.ItemCount("gold"), "Positive control: the first play really executes its reward.");
            Assert.AreEqual("Old", view.Dialogue);
            string before = Game.Core.Persistence.SaveCodec.Encode(core.Player, "isolated", DateTime.UnixEpoch);
            int position = runner.Snapshot().InstructionIndex;
            int history = presenter.Backlog.Count;
            presenter.SetLocalization(newService);
            Assert.AreEqual("New", view.Dialogue);
            int writes = view.DialogueWrites;
            oldService.SetLocale("en");
            Assert.AreEqual(writes, view.DialogueWrites, "The old publisher must not trigger even a redundant render.");
            presenter.SetLocalization(newService);
            writes = view.DialogueWrites;
            newService.SetLocale("en");
            Assert.AreEqual(writes + 1, view.DialogueWrites, "Rebinding the same service must retain one subscription.");
            Assert.AreEqual("New English", view.Dialogue);
            Assert.AreEqual(position, runner.Snapshot().InstructionIndex);
            Assert.AreEqual(history, presenter.Backlog.Count);
            Assert.AreEqual(before, Game.Core.Persistence.SaveCodec.Encode(core.Player, "isolated", DateTime.UnixEpoch));
            presenter.Dispose();
        }

        private sealed class View : IStoryView
        {
            public bool IsVisible { get; set; }
            public string Dialogue, Speaker;
            public int DialogueWrites;
            public IReadOnlyList<string> Options = Array.Empty<string>();
            public IReadOnlyList<BacklogEntry> History;
            public void SetSpeaker(string name) => Speaker = name;
            public void SetDialogue(string text) { Dialogue = text; DialogueWrites++; }
            public void ShowOptions(IReadOnlyList<string> values) => Options = values;
            public void HideOptions() => Options = Array.Empty<string>();
            public void SetBackground(string id, string variant) { }
            public void SetCharacterVisible(string id, bool value) { }
            public void SetCharacterExpression(string id, string value) { }
            public void SetCharacterMotion(string id, string value) { }
            public void SetCg(string id) { }
            public void SetUiVisible(bool value) { }
            public void UpdateBacklog(IReadOnlyList<BacklogEntry> entries) => History = entries;
            public void PlayBgm(string id) { }
            public void PlaySe(string id) { }
            public void PlayVoice(string id) { }
        }

        [Test]
        public void PackagedStory_DisplaysTranslations_AndLocaleSwitchDoesNotAdvanceOrDuplicateHistory()
        {
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var core = new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(42), clock,
                new RatingPolicy(Rating.G, Rating.G));
            var loc = new LocalizationService();
            loc.LoadFromDirectory(Path.Combine(TestPaths.RepoRootDir(), "client/Assets/StreamingAssets/Loc"));
            string text = File.ReadAllText(Path.Combine(TestPaths.RepoRootDir(), "client/Assets/StreamingAssets/Story/route_char26_ch1.txt"));
            var runner = new MiniScriptRunner(text);
            var presenter = new StoryPresenter(new StoryPlaybackController(runner, core), loc);
            StoryCommandRegistry.Register(runner, core, presenter);
            var view = new View();
            presenter.AttachView(view);
            presenter.Start();
            Assert.AreEqual(loc.Get(runner.CurrentLine.TextKey), view.Dialogue, "Positive control: resolve the shipped key, not a synthetic string.");
            Assert.AreNotEqual(runner.CurrentLine.TextKey, view.Dialogue);
            Assert.AreEqual(loc.Get("char/char26_ayame_ninja.name"), view.Speaker);
            string lineId = runner.CurrentLine.LineId;
            foreach (string language in new[] { "en", "ja", "zh-CN", "zh-TW" })
            {
                loc.SetLocale(language);
                Assert.AreEqual(loc.Get(runner.CurrentLine.TextKey), view.Dialogue);
                Assert.AreEqual(lineId, runner.CurrentLine.LineId);
                Assert.AreEqual(1, presenter.Backlog.Count);
                Assert.AreEqual(view.Dialogue, view.History[0].TextKey);
                Assert.AreEqual(loc.Get("char/char26_ayame_ninja.name"), view.Speaker);
                Assert.AreEqual(view.Speaker, view.History[0].Speaker);
            }
            while (runner.CurrentOptions.Count == 0) presenter.Advance();
            int historyCount = presenter.Backlog.Count;
            foreach (string language in new[] { "en", "ja", "zh-CN", "zh-TW" })
            {
                loc.SetLocale(language);
                CollectionAssert.AreEqual(runner.CurrentOptions.Select(o => loc.Get(o.TextKey)), view.Options);
                Assert.AreEqual(historyCount, presenter.Backlog.Count);
                Assert.IsFalse(runner.IsEnded);
            }
            presenter.Dispose();
            string old = view.Dialogue;
            loc.SetLocale("en");
            Assert.AreEqual(old, view.Dialogue, "Detached views must stop receiving locale events.");
        }
    }
}
