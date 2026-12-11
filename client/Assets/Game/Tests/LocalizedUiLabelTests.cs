#if UNITY_2021_1_OR_NEWER
using System.Collections.Generic;
using Game.Core.Localization;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Tests
{
    public sealed class LocalizedUiLabelTests
    {
        private GameObject _object;
        private LocalizationService _localization;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            _localization = new LocalizationService();
            _localization.LoadLocale("zh-TW", new Dictionary<string, string> { ["ui.test"] = "測試" });
            _localization.LoadLocale("en", new Dictionary<string, string> { ["ui.test"] = "Test" });
            GameServices.Install(null, null, null, null, localization: _localization);
            _object = new GameObject("IsolatedLocalizedLabel", typeof(RectTransform), typeof(Text));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_object);
            GameServices.Clear();
        }

        [Test]
        public void EmptyKey_ClearsText_AndUnsubscribesPreviousKey()
        {
            var text = _object.GetComponent<Text>();
            text.SetLocalized("ui.test");
            Assert.AreEqual("測試", text.text, "Positive control: original binding is active.");
            text.SetLocalized(string.Empty);
            Assert.AreEqual(string.Empty, text.text);
            _localization.SetLocale("en");
            Assert.AreEqual(string.Empty, text.text);
        }

        [Test]
        public void RawOverride_AndServiceReplacement_DetachPreviousSubscriptions()
        {
            var text = _object.GetComponent<Text>();
            text.SetLocalized("ui.test");
            text.SetUiText("Player memo");
            _localization.SetLocale("en");
            Assert.AreEqual("Player memo", text.text);
            var replacement = new LocalizationService("en");
            replacement.LoadLocale("en", new Dictionary<string, string> { ["ui.test"] = "Replacement" });
            GameServices.Install(null, null, null, null, localization: replacement);
            text.SetLocalized("ui.test");
            Assert.AreEqual("Replacement", text.text);
            _localization.SetLocale("zh-TW");
            Assert.AreEqual("Replacement", text.text);
        }

        [Test]
        public void ExplicitService_OverridesGlobal_AndCanReturnToGlobal()
        {
            var text = _object.GetComponent<Text>();
            text.SetLocalized("ui.test");
            Assert.AreEqual("測試", text.text, "Positive control: the global binding is active.");
            var scoped = new LocalizationService("en");
            scoped.LoadLocale("en", new Dictionary<string, string> { ["ui.test"] = "Scoped" });
            scoped.LoadLocale("ja", new Dictionary<string, string> { ["ui.test"] = "Scoped Japanese" });
            var label = text.GetComponent<LocalizedUiLabel>();
            label.SetLocalizationService(scoped);
            Assert.AreEqual("Scoped", text.text);
            _localization.SetLocale("en");
            Assert.AreEqual("Scoped", text.text, "The previous global subscription must be detached.");
            scoped.SetLocale("ja");
            Assert.AreEqual("Scoped Japanese", text.text);

            label.SetLocalizationService(null);
            Assert.AreEqual("Test", text.text);
            scoped.SetLocale("en");
            Assert.AreEqual("Test", text.text, "The explicit service must be detached after override removal.");
            _localization.SetLocale("zh-TW");
            Assert.AreEqual("測試", text.text);
        }

        [Test]
        public void ExplicitService_SurvivesDisable_AndReenableRendersLatestLocale()
        {
            var text = _object.GetComponent<Text>();
            text.SetLocalized("ui.test");
            var scoped = new LocalizationService("en");
            scoped.LoadLocale("en", new Dictionary<string, string> { ["ui.test"] = "Scoped" });
            scoped.LoadLocale("ja", new Dictionary<string, string> { ["ui.test"] = "Scoped Japanese" });
            text.GetComponent<LocalizedUiLabel>().SetLocalizationService(scoped);
            Assert.AreEqual("Scoped", text.text, "Positive control: the explicit binding is active.");
            _object.SetActive(false);
            scoped.SetLocale("ja");
            Assert.AreEqual("Scoped", text.text, "Disabled labels must not retain a live subscription.");
            _object.SetActive(true);
            Assert.AreEqual("Scoped Japanese", text.text);
            text.SetUiText("Player memo");
            scoped.SetLocale("en");
            _localization.SetLocale("en");
            Assert.AreEqual("Player memo", text.text);
            text.SetLocalized("ui.test");
            Assert.AreEqual("Test", text.text, "Clearing a binding also clears its explicit service.");
        }
    }
}
#endif
