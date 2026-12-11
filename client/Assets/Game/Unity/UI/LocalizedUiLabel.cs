using System;
using Game.Core.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Text))]
    public sealed class LocalizedUiLabel : MonoBehaviour
    {
        private LocalizedTextBinding _binding;
        private string _key;
        private object[] _arguments = Array.Empty<object>();
        private Func<ILocalizationService, string> _textFactory;
        private ILocalizationService _service;
        private ILocalizationService _serviceOverride;
        private Action _afterRender;

        public void SetLocalizationService(ILocalizationService service)
        {
            _serviceOverride = service;
            RefreshService();
        }

        public void Configure(string key, params object[] arguments)
        {
            if (string.IsNullOrEmpty(key))
            {
                Clear();
                GetComponent<Text>().text = string.Empty;
                return;
            }
            _key = key;
            _textFactory = null;
            _afterRender = null;
            _arguments = (object[])(arguments ?? Array.Empty<object>()).Clone();
            RefreshService();
        }

        public void ConfigureRenderer(Func<ILocalizationService, string> textFactory, Action afterRender = null)
        {
            _key = null;
            _textFactory = textFactory ?? throw new ArgumentNullException(nameof(textFactory));
            _afterRender = afterRender;
            RefreshService();
        }

        public void RefreshService()
        {
            if (string.IsNullOrEmpty(_key) && _textFactory == null) return;
            var service = _serviceOverride ?? GameServices.Localization ?? LocalizationResolver.GetFallbackService();
            var label = GetComponent<Text>();
            if (service == null)
            {
                _binding?.Dispose();
                _binding = null;
                _service = null;
                label.text = string.IsNullOrEmpty(_key) ? string.Empty : "[" + _key + "]";
                return;
            }
            if (_binding == null || !ReferenceEquals(_service, service))
            {
                _binding?.Dispose();
                _service = service;
                _binding = new LocalizedTextBinding(service, value =>
                {
                    if (label == null) return;
                    label.text = value;
                    _afterRender?.Invoke();
                });
            }
            if (_textFactory != null) _binding.SetRenderer(_textFactory);
            else _binding.Set(_key, _arguments);
            if (!isActiveAndEnabled) { _binding.Dispose(); _binding = null; }
        }

        public void Clear()
        {
            _binding?.Dispose();
            _binding = null;
            _key = null;
            _textFactory = null;
            _service = null;
            _serviceOverride = null;
            _afterRender = null;
            _arguments = Array.Empty<object>();
        }

        private void OnEnable() => RefreshService();
        private void OnDisable() { _binding?.Dispose(); _binding = null; }
        private void OnDestroy() => Clear();
    }

    public static class LocalizedUiTextExtensions
    {
        public static void SetLocalizedRenderer(this Text target, Func<ILocalizationService, string> textFactory, Action afterRender = null)
        {
            if (target == null) return;
            var binding = target.GetComponent<LocalizedUiLabel>() ?? target.gameObject.AddComponent<LocalizedUiLabel>();
            binding.ConfigureRenderer(textFactory, afterRender);
        }
        public static void SetLocalized(this Text target, string key, params object[] arguments)
        {
            if (target == null) return;
            var binding = target.GetComponent<LocalizedUiLabel>() ?? target.gameObject.AddComponent<LocalizedUiLabel>();
            binding.Configure(LocalizationService.NormalizeKey(key), arguments);
        }

        public static void SetUiText(this Text target, string value)
        {
            if (target == null) return;
            if (value != null && value.StartsWith("loc:", StringComparison.OrdinalIgnoreCase))
                target.SetLocalized(value);
            else
            {
                target.GetComponent<LocalizedUiLabel>()?.Clear();
                target.text = value ?? string.Empty;
            }
        }
    }
}
