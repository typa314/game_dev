using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Game.Core.Localization;
using Game.Core;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Core.Persistence;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class UiLocalizationBindingTests
    {
        private sealed class CatalogEntry
        {
            public string text { get; set; }
            public string key { get; set; }
            public List<CatalogLocation> locations { get; set; }
            public bool removed_initial_sample { get; set; }
        }
        private sealed class CatalogLocation { public string file { get; set; } }

        [Test]
        public void ExtractedUiLabels_UseKeysOrRemoveSampleValues_AndHaveFourPackagedTranslations()
        {
            string root = TestPaths.RepoRootDir();
            var catalog = JsonConvert.DeserializeObject<List<CatalogEntry>>(File.ReadAllText(Path.Combine(root, "data/ui_text_catalog.json")));
            var loc = new LocalizationService();
            loc.LoadFromDirectory(Path.Combine(root, "client/Assets/StreamingAssets/Loc"));
            Assert.Greater(catalog.Count, 100, "Positive control: inspect the actual page catalog.");
            foreach (var entry in catalog)
            {
                if (!entry.removed_initial_sample)
                    foreach (string language in new[] { "zh-TW", "en", "ja", "zh-CN" })
                        Assert.IsTrue(loc.Has(entry.key, language), entry.key + ":" + language);
                string literal = Regex.Escape(JsonConvert.ToString(entry.text));
                foreach (var location in entry.locations)
                {
                    string source = File.ReadAllText(Path.Combine(root, location.file));
                    Assert.IsFalse(Regex.IsMatch(source, @"\.text\s*=\s*" + literal + @"\s*;"), location.file + ":" + entry.text);
                    Assert.IsFalse(Regex.IsMatch(source, @"\.SetUiText\(\s*" + literal + @"\s*\)"), location.file + ":" + entry.text);
                    Assert.IsFalse(Regex.IsMatch(source, @"(?:CreateLabel|CreateText|CreateButton|CreateMenuButton)\([^,\r\n]+,\s*""[^""\r\n]*"",\s*" + literal), location.file + ":" + entry.text);
                }
            }
        }

        [Test]
        public void NestedTextArguments_AreResolvedAgainWhenLocaleChanges()
        {
            var loc = new LocalizationService();
            loc.LoadLocale("zh-TW", new Dictionary<string, string> { ["ui.wrapper"] = "角色：{0}", ["char.name"] = "櫻" });
            loc.LoadLocale("en", new Dictionary<string, string> { ["ui.wrapper"] = "Character: {0}", ["char.name"] = "Sakura" });
            string displayed = null;
            using (var binding = new LocalizedTextBinding(loc, s => displayed = s))
            {
                binding.Set("ui.wrapper", LocalizedTextBinding.Key("char.name"));
                Assert.AreEqual("角色：櫻", displayed);
                loc.SetLocale("en");
                Assert.AreEqual("Character: Sakura", displayed);
            }
        }

        [Test]
        public void Renderer_UsesLatestReadOnlyValues_OnLocaleChanges_AndStopsAfterDispose()
        {
            var loc = new LocalizationService();
            loc.LoadLocale("zh-TW", new Dictionary<string, string> { ["ui.value"] = "數量 {0}" });
            loc.LoadLocale("en", new Dictionary<string, string> { ["ui.value"] = "Count {0}" });
            int value = 4, calls = 0;
            string displayed = null;
            var binding = new LocalizedTextBinding(loc, s => displayed = s);
            binding.SetRenderer(service => { calls++; return service.Get("ui.value", value); });
            Assert.AreEqual("數量 4", displayed);
            value = 9;
            loc.SetLocale("en");
            Assert.AreEqual("Count 9", displayed);
            Assert.AreEqual(9, value, "Formatting must not mutate the game value.");
            binding.Dispose();
            loc.SetLocale("zh-TW");
            Assert.AreEqual(2, calls);
        }

        [TestCase("zh-TW")]
        [TestCase("en")]
        [TestCase("ja")]
        [TestCase("zh-CN")]
        public void PackagedGraph_FormatsChoices_AndDoesNotExposeUnvisitedNodeIds(string language)
        {
            string root = TestPaths.RepoRootDir();
            var loc = new LocalizationService(language);
            loc.LoadFromDirectory(Path.Combine(root, "client/Assets/StreamingAssets/Loc"));
            string script = File.ReadAllText(Path.Combine(root, "client/Assets/StreamingAssets/Story/route_char26_ch1.txt"));
            var graph = StoryBranchGraphBuilder.Build(script, new HashSet<string> { "Start", "route_char26_ch1_A" });
            string displayed = StoryGraphTextFormatter.Render(graph, loc);
            StringAssert.Contains(loc.Get("story.route_char26_ch1.opt_a"), displayed);
            Assert.IsFalse(displayed.Contains("story.route_char26_ch1.opt_"));
            Assert.IsFalse(displayed.Contains("route_char26_ch1_B"));
            StringAssert.Contains(loc.Get("ui.story.graph_unknown"), displayed);
        }

        [Test]
        public void ActualUiKeyReferences_AndAllMasterSkillRoleKeys_HaveFourTranslations()
        {
            string root = TestPaths.RepoRootDir();
            var loc = new LocalizationService();
            loc.LoadFromDirectory(Path.Combine(root, "client/Assets/StreamingAssets/Loc"));
            var paths = Directory.GetFiles(Path.Combine(root, "client/Assets/Game/Unity/UI"), "*.cs").ToList();
            paths.Add(Path.Combine(root, "client/Assets/Game/Unity/Battle/BattlePageView.cs"));
            paths.Add(Path.Combine(root, "client/Assets/Game/Core/Story/StoryGraphTextFormatter.cs"));
            var keys = new HashSet<string>();
            foreach (string path in paths)
                foreach (Match match in Regex.Matches(File.ReadAllText(path), "\"(?:loc:)?((?:text\\.)?ui\\.[a-zA-Z0-9_.]+)\""))
                    if (!match.Groups[1].Value.EndsWith(".", StringComparison.Ordinal)) keys.Add(match.Groups[1].Value);
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            foreach (var character in master.Characters.Values)
            {
                keys.Add("ui.role." + character.Role);
                keys.Add("ui.effect." + character.Battle.Skill.EffectType);
                keys.Add("skill/" + character.Battle.Skill.Id + ".name");
            }
            foreach (var costume in master.Costumes.Values) keys.Add("costume/" + costume.Id + ".name");
            Assert.Greater(keys.Count, 150, "Positive control: scan actual UI references.");
            foreach (string language in new[] { "zh-TW", "en", "ja", "zh-CN" })
                foreach (string key in keys) Assert.IsTrue(loc.Has(key, language), language + ":" + key);
            TestContext.WriteLine($"actual_ui_and_master_keys={keys.Count}; locales=4");
        }

        [Test]
        public void UiSource_DoesNotContainUntranslatedCjkLiterals_ExceptLanguageAutonymsAndLineWrapping()
        {
            string directory = Path.Combine(TestPaths.RepoRootDir(), "client/Assets/Game/Unity/UI");
            foreach (string path in Directory.GetFiles(directory, "*.cs"))
            foreach (string line in File.ReadLines(path))
            {
                string code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.Contains("[Header(") || code.Contains("[Tooltip(") || code.Contains("Debug.Log")) continue;
                bool languageAutonyms = Path.GetFileName(path) == "SettingsModalView.cs" && code.StartsWith("string[] labels", StringComparison.Ordinal);
                bool layoutOnly = Path.GetFileName(path) == "LobbyView.cs" && (code.Contains("displayText.Contains(") || code.Contains("displayText.Replace("));
                if (languageAutonyms || layoutOnly) continue;
                Assert.IsFalse(Regex.IsMatch(code, "\"[^\"\\r\\n]*[\u4e00-\u9fff][^\"\\r\\n]*\""), Path.GetFileName(path) + ":" + code);
            }
        }

        [Test]
        public void AllPackagedStories_IncludingLegacyRoutes_HaveFourLocaleLineAndChoiceKeys()
        {
            string root = TestPaths.RepoRootDir();
            var loc = new LocalizationService();
            loc.LoadFromDirectory(Path.Combine(root, "client/Assets/StreamingAssets/Loc"));
            var files = Directory.GetFiles(Path.Combine(root, "client/Assets/StreamingAssets/Story"), "*.txt");
            Assert.AreEqual(263, files.Length, "Positive control: include 250 routes (50 chars x 5 ch) plus prologue and 12 encounters.");
            foreach (string path in files)
            {
                var script = MiniScript.Parse(File.ReadAllText(path));
                foreach (var instruction in script.Nodes.Values.SelectMany(n => n.Instructions))
                {
                    string key = instruction is LineInstruction line ? line.TextKey : instruction is OptionInstruction option ? option.TextKey : null;
                    if (key == null) continue;
                    foreach (string language in new[] { "zh-TW", "en", "ja", "zh-CN" })
                        Assert.IsTrue(loc.Has(key, language), Path.GetFileName(path) + ":" + language + ":" + key);
                }
            }
        }

        [TestCase("zh-TW")]
        [TestCase("en")]
        [TestCase("ja")]
        [TestCase("zh-CN")]
        public void Feedback_TranslatesActualPresenterMessages_WithoutLeakingUnknownErrorCodes(string language)
        {
            var loc = new LocalizationService(language);
            loc.LoadFromDirectory(Path.Combine(TestPaths.RepoRootDir(), "client/Assets/StreamingAssets/Loc"));
            Assert.AreEqual(loc.Get("ui.feedback.level", "8"), UiFeedbackFormatter.Render(loc, "Level Up! New Level: 8", true));
            Assert.AreEqual(loc.Get("ui.feedback.advance", "SSR2"), UiFeedbackFormatter.Render(loc, "Advance Succeeded! Tier: SSR2", true));
            Assert.AreEqual(loc.Get("feedback/COSTUME_EQUIPPED"), UiFeedbackFormatter.Render(loc, "COSTUME_EQUIPPED", true));
            Assert.AreEqual(loc.Get("ui.feedback.failure"), UiFeedbackFormatter.Render(loc, "unrecognized_internal_error_42", false));
        }

        [TestCase("zh-TW", "手動存檔")]
        [TestCase("en", "Manual save")]
        [TestCase("ja", "手動セーブ")]
        [TestCase("zh-CN", "手动存档")]
        public void SavedMemoPrefix_AfterJsonReadback_RendersLocalizedCaption(string language, string expectedCaption)
        {
            var loc = new LocalizationService(language);
            loc.LoadFromDirectory(Path.Combine(TestPaths.RepoRootDir(), "client/Assets/StreamingAssets/Loc"));
            var saved = new StorySlot { Memo = "loc:ui.save.memo_manual", Node = "Start", SavedAtUtc = "2026-11-16T04:00:00Z" };
            var loaded = SaveCodec.DecodeStorySlot(SaveCodec.EncodeStorySlot(saved));
            Assert.AreEqual("loc:ui.save.memo_manual", loaded.Memo, "Positive control: the persisted token retains its prefix.");
            string displayed = null;
            using (var binding = new LocalizedTextBinding(loc, s => displayed = s))
                binding.Set("text.ui.save.detail", loaded.Node,
                    LocalizedTextBinding.Key("ui.save.memo_wrapper", LocalizedTextBinding.Key(loaded.Memo)), loaded.SavedAtUtc);
            StringAssert.Contains(expectedCaption, displayed);
            Assert.IsFalse(displayed.Contains("loc:"));
            StringAssert.Contains("2026-11-16T04:00:00Z", displayed);
        }

        [Test]
        public void SwitchingLocale_RendersFormattedValue_WithoutRebinding_AndDisposeStopsUpdates()
        {
            var loc = new LocalizationService();
            loc.LoadLocale("zh-TW", new Dictionary<string, string> { ["ui.counter"] = "剩餘 {0} 次" });
            loc.LoadLocale("en", new Dictionary<string, string> { ["ui.counter"] = "{0} remaining" });
            loc.LoadLocale("ja", new Dictionary<string, string> { ["ui.counter"] = "残り {0} 回" });
            loc.LoadLocale("zh-CN", new Dictionary<string, string> { ["ui.counter"] = "剩余 {0} 次" });
            int renders = 0;
            string displayed = null;
            var binding = new LocalizedTextBinding(loc, s => { displayed = s; renders++; });
            object[] args = { 7 };
            binding.Set("ui.counter", args);
            args[0] = 99;
            Assert.AreEqual("剩餘 7 次", displayed, "Positive control: value is formatted, not a raw key.");
            foreach (string language in new[] { "en", "ja", "zh-CN", "zh-TW" })
            {
                loc.SetLocale(language);
                Assert.AreEqual(loc.Get("ui.counter", 7), displayed);
            }
            Assert.AreEqual(5, renders);
            binding.Set("ui.counter", 3);
            Assert.AreEqual("剩餘 3 次", displayed);
            binding.Dispose();
            int before = renders;
            loc.SetLocale("en");
            Assert.AreEqual(before, renders);
            binding.Dispose();
            Assert.Throws<ObjectDisposedException>(() => binding.Set("ui.counter", 1));
            TestContext.WriteLine("locale_events=4; formatted_value=7; caller_arguments_mutated=99; render_count=5; dispose_blocks_events=true");
        }
    }
}
