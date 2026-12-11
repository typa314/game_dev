using System;
using Game.Core.Persistence;
using Game.Core.Story.MiniScript;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class StoryResumeRegressionTests
    {
        [Test]
        public void MissingNodeWithoutFallback_IsRejected()
        {
            var script = MiniScript.Parse("[node Another]\nline first narrator First\nend");
            var runner = new MiniScriptRunner(script);
            var slot = new StorySlot { Node = "Deleted" };
            Assert.IsFalse(new StorySaveService().ApplyToRunner(slot, runner, script));
            Assert.IsNull(runner.CurrentNodeName);
        }

        private const string ScriptText = @"[node Start]
command reward
line first narrator First
line second narrator Second
option Choose -> Ending
[node Ending]
line final narrator Final
end";

        [TestCase(false)]
        [TestCase(true)]
        public void SavedStory_RestoresExactPosition_WithoutReplayingCommands(bool atChoice)
        {
            var script = MiniScript.Parse(ScriptText);
            var original = new MiniScriptRunner(script);
            int rewards = 0;
            original.RegisterCommand("reward", _ => rewards++);
            original.Start("Start");
            original.Continue();
            original.Continue();
            if (atChoice) original.Continue();
            Assert.AreEqual(1, rewards, "Positive control: the reward command really ran.");
            var saves = new StorySaveService();
            var slot = saves.Save("slot_001", original);
            slot = SaveCodec.DecodeStorySlot(SaveCodec.EncodeStorySlot(slot));
            var loaded = new MiniScriptRunner(script);
            loaded.RegisterCommand("reward", _ => rewards++);
            Assert.IsTrue(saves.ApplyToRunner(slot, loaded, script, out bool restoredSnapshot));
            Assert.IsTrue(restoredSnapshot, "The saved yield must use Restore instead of restarting its node.");
            if (atChoice)
            {
                Assert.AreEqual(1, loaded.CurrentOptions.Count);
                loaded.Choose(0);
                Assert.AreEqual("final", loaded.CurrentLine.LineId);
            }
            else
            {
                Assert.IsNotNull(loaded.CurrentLine);
                Assert.AreEqual("second", loaded.CurrentLine.LineId);
            }
            Assert.AreEqual(1, rewards, "Loading must not replay a reward before the saved line.");
        }
    }
}
