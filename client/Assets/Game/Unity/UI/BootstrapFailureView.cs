using System;
using Game.Core.Diagnostics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    public sealed class BootstrapFailureView : MonoBehaviour
    {
        private Text _title;
        private Text _message;
        private Text _code;
        private Text _retryLabel;
        private Button _retryButton;
        private Action _retry;
        private bool _retrying;
        private GameObject _ownedEventSystem;

        public BootstrapFailureKind Kind { get; private set; }
        public string MessageText => _message != null ? _message.text : string.Empty;
        public Button RetryButton => _retryButton;

        public void Show(BootstrapFailureKind kind, string locale, Action retry)
        {
            EnsureUi();
            Kind = kind;
            _retry = retry;
            var message = BootstrapFailureMessages.Get(kind, locale);
            _title.text = message.Title;
            _message.text = message.Body;
            _code.text = message.Code;
            _retryLabel.text = message.Retry;
            _retryButton.interactable = !_retrying;
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);

        private void EnsureUi()
        {
            if (_retryButton != null) return;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            gameObject.AddComponent<GraphicRaycaster>();
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                _ownedEventSystem = new GameObject("BootErrorEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                _ownedEventSystem.transform.SetParent(transform.parent, false);
            }
            ProceduralUiKit.CreatePanel(transform, "Mask", Vector2.zero, Vector2.one, new Color(.035f, .045f, .075f, 1f));
            _title = Label("Title", new Vector2(.12f, .7f), new Vector2(.88f, .88f), 30);
            _message = Label("Message", new Vector2(.12f, .35f), new Vector2(.88f, .7f), 22);
            _code = Label("Code", new Vector2(.15f, .26f), new Vector2(.85f, .34f), 16);
            _retryButton = ProceduralUiKit.CreateButton(transform, "Retry", string.Empty, new Vector2(.32f, .1f), new Vector2(.68f, .23f),
                OnRetry, new Color(.2f, .35f, .6f), 22);
            _retryLabel = _retryButton.GetComponentInChildren<Text>();
        }

        private Text Label(string name, Vector2 min, Vector2 max, int size)
        {
            var label = ProceduralUiKit.CreateText(transform, name, string.Empty, min, max, size, Color.white);
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        private void OnRetry()
        {
            if (_retrying || _retry == null) return;
            _retrying = true;
            _retryButton.interactable = false;
            try { _retry(); }
            finally
            {
                _retrying = false;
                if (_retryButton != null) _retryButton.interactable = true;
            }
        }

        private void OnDestroy()
        {
            if (_ownedEventSystem == null) return;
            if (Application.isPlaying) Destroy(_ownedEventSystem);
            else DestroyImmediate(_ownedEventSystem);
        }
    }
}
