#if UNITY_2021_1_OR_NEWER
using System.Collections;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    [TestFixture]
    public sealed class LobbyDynamicPortraitTests
    {
        private GameObject _holder;
        private RectTransform _charRt;
        private RectTransform _pedestalRt;
        private Image _pedestalImg;
        private RectTransform _bubbleRt;
        private LobbyDynamicPortrait _portrait;

        [SetUp]
        public void SetUp()
        {
            _holder = new GameObject("Test_DynamicPortrait_Holder");

            var charGo = new GameObject("CharStand");
            charGo.transform.SetParent(_holder.transform);
            _charRt = charGo.AddComponent<RectTransform>();
            _charRt.anchoredPosition = new Vector2(0f, -50f);
            _charRt.localScale = Vector3.one;
            _charRt.localEulerAngles = Vector3.zero;

            var pedGo = new GameObject("Pedestal");
            pedGo.transform.SetParent(_holder.transform);
            _pedestalRt = pedGo.AddComponent<RectTransform>();
            _pedestalImg = pedGo.AddComponent<Image>();
            _pedestalImg.color = new Color(0f, 0.85f, 1f, 0.55f);

            var bubbleGo = new GameObject("Bubble");
            bubbleGo.transform.SetParent(_holder.transform);
            _bubbleRt = bubbleGo.AddComponent<RectTransform>();
            _bubbleRt.anchoredPosition = new Vector2(170f, 0f);

            _portrait = charGo.AddComponent<LobbyDynamicPortrait>();
            _portrait.Initialize(_charRt, _pedestalRt, _pedestalImg, _bubbleRt);
        }

        [TearDown]
        public void TearDown()
        {
            if (_holder != null)
            {
                Object.DestroyImmediate(_holder);
            }
        }

        [Test]
        public void M1_DynamicPortrait_1_InitializesAndCapturesBaseTransforms()
        {
            Assert.IsNotNull(_portrait);
            AssertCharacterUnchanged();
        }

        [Test]
        public void Idle_PreservesWholeCharacterTransform()
        {
            for (int frame = 0; frame < 360; frame++)
            {
                _portrait.SimulateTick(1f / 60f);
                AssertCharacterUnchanged();
            }
        }

        [Test]
        public void AmbientEffects_ContinueWithoutMovingCharacter()
        {
            _portrait.SimulateTick(0.3f);
            Assert.AreNotEqual(new Vector2(170f, 0f), _bubbleRt.anchoredPosition);
            Assert.AreNotEqual(0f, _pedestalRt.localEulerAngles.z);
            Assert.AreNotEqual(0.55f, _pedestalImg.color.a);
            AssertCharacterUnchanged();
        }

        [Test]
        public void M1_DynamicPortrait_6_HoloPedestal_RotatesAndPulsesAlpha()
        {
            float initZ = _pedestalRt.localEulerAngles.z;
            _portrait.SimulateTick(1.0f);

            Assert.AreNotEqual(initZ, _pedestalRt.localEulerAngles.z, "全息底座應隨時間自轉");
            Assert.Greater(_pedestalImg.color.a, 0.25f, "底座微光 Alpha 應在正常範圍");
            Assert.LessOrEqual(_pedestalImg.color.a, 0.75f, "底座微光 Alpha 應在正常上限範圍");
        }

        [Test]
        public void M1_DynamicPortrait_7_ResetToBase_RestoresTransform()
        {
            _portrait.SimulateTick(1.5f);
            _portrait.ResetToBase();

            AssertCharacterUnchanged();
            Assert.AreEqual(new Vector2(170f, 0f), _bubbleRt.anchoredPosition);
        }

        private void AssertCharacterUnchanged()
        {
            Assert.AreEqual(new Vector2(0f, -50f), _charRt.anchoredPosition);
            Assert.AreEqual(Vector3.one, _charRt.localScale);
            Assert.AreEqual(Vector3.zero, _charRt.localEulerAngles);
        }
    }

    public sealed class StaticPortraitMotionRegressionTests
    {
        [UnityTest]
        public IEnumerator ActualFrames_IdleAndRepeatedLobbyClicks_PreservePortraitTransforms()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            GameServices.Clear();
            var staticGo = new GameObject("StaticPortrait", typeof(SpriteRenderer));
            var lobbyGo = new GameObject("LobbyUI");
            try
            {
                staticGo.transform.localScale = new Vector3(1.2f, 0.9f, 1f);
                staticGo.transform.localPosition = new Vector3(2f, 3f, 0f);
                staticGo.transform.localRotation = Quaternion.Euler(0f, 0f, 5f);
                var view = staticGo.AddComponent<StaticPortraitView>();
                var lobby = lobbyGo.AddComponent<LobbyView>();
                lobby.EnsureUIHierarchy();
                var character = lobbyGo.transform.Find("CharacterStandArea").GetComponent<RectTransform>();
                var scale = character.localScale;
                var position = character.anchoredPosition;
                var rotation = character.localRotation;
                float startTime = Time.time;
                for (int frame = 0; frame < 30; frame++)
                {
                    if (frame % 3 == 0)
                    {
                        character.GetComponent<Button>().onClick.Invoke();
                        view.PlayMotion("tap_head");
                        view.SetExpression("smile");
                        view.LookAt(new Vector2(frame * 100f, frame * 50f));
                    }
                    yield return null;
                    Assert.AreEqual(new Vector3(1.2f, 0.9f, 1f), staticGo.transform.localScale);
                    Assert.AreEqual(new Vector3(2f, 3f, 0f), staticGo.transform.localPosition);
                    Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 0f, 5f), staticGo.transform.localRotation), 0.001f);
                    Assert.AreEqual(scale, character.localScale);
                    Assert.AreEqual(position, character.anchoredPosition);
                    Assert.Less(Quaternion.Angle(rotation, character.localRotation), 0.001f);
                }
                Assert.Greater(Time.time, startTime, "Actual Update frames must have elapsed.");
                Assert.IsTrue(lobbyGo.transform.Find("SpeechBubble").gameObject.activeSelf);
                TestContext.Progress.WriteLine($"frames=30 clicks=10 elapsed={Time.time - startTime:F3}s speechBubble=active transforms=unchanged");
            }
            finally
            {
                Object.DestroyImmediate(staticGo);
                Object.DestroyImmediate(lobbyGo);
                GameServices.Clear();
            }
            yield return new ExitPlayMode();
        }
    }
}
#endif
