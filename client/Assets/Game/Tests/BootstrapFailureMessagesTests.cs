using Game.Core.Diagnostics;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class BootstrapFailureMessagesTests
    {
        [TestCase("zh-TW")]
        [TestCase("zh-CN")]
        [TestCase("ja")]
        [TestCase("en")]
        public void FailureCategories_HaveIndependentBuiltInMessages(string locale)
        {
            var data = BootstrapFailureMessages.Get(BootstrapFailureKind.MasterData, locale);
            var save = BootstrapFailureMessages.Get(BootstrapFailureKind.SaveData, locale);
            var other = BootstrapFailureMessages.Get(BootstrapFailureKind.Other, locale);
            Assert.AreEqual("BOOT-DATA", data.Code);
            Assert.AreEqual("BOOT-SAVE", save.Code);
            Assert.AreEqual("BOOT-OTHER", other.Code);
            Assert.AreNotEqual(data.Body, save.Body);
            Assert.AreNotEqual(save.Body, other.Body);
            Assert.IsNotEmpty(data.Title);
            Assert.IsNotEmpty(save.Retry);
            Assert.IsNotEmpty(other.Body);
        }

        [Test]
        public void UnknownLocale_UsesBuiltInEnglish_WithoutReadingDictionaries()
        {
            Assert.AreEqual("Unable to start", BootstrapFailureMessages.Get(BootstrapFailureKind.SaveData, "missing-locale").Title);
        }
    }
}
