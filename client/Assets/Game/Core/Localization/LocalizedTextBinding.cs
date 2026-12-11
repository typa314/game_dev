using System;

namespace Game.Core.Localization
{
    public sealed class LocalizedTextBinding : IDisposable
    {
        private readonly ILocalizationService _localization;
        private readonly Action<string> _render;
        private string _key;
        private object[] _arguments = Array.Empty<object>();
        private bool _disposed;
        private Func<ILocalizationService, string> _textFactory;

        private sealed class KeyArgument
        {
            public string Key;
            public object[] Arguments;
        }

        public static object Key(string key, params object[] arguments)
        {
            return new KeyArgument { Key = key, Arguments = (object[])(arguments ?? Array.Empty<object>()).Clone() };
        }
        public LocalizedTextBinding(ILocalizationService localization, Action<string> render)
        {
            _localization = localization ?? throw new ArgumentNullException(nameof(localization));
            _render = render ?? throw new ArgumentNullException(nameof(render));
            _localization.LocaleChanged += OnLocaleChanged;
        }

        public void Set(string key, params object[] arguments)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LocalizedTextBinding));
            _key = key ?? string.Empty;
            _textFactory = null;
            _arguments = (object[])(arguments ?? Array.Empty<object>()).Clone();
            Refresh();
        }

        public void SetRenderer(Func<ILocalizationService, string> textFactory)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LocalizedTextBinding));
            _textFactory = textFactory ?? throw new ArgumentNullException(nameof(textFactory));
            _key = null;
            Refresh();
        }

        private object[] ResolveArguments(object[] arguments)
        {
            var result = new object[arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
                result[i] = arguments[i] is KeyArgument key
                    ? _localization.Get(key.Key, ResolveArguments(key.Arguments)) : arguments[i];
            return result;
        }

        private void OnLocaleChanged(string locale) => Refresh();

        private void Refresh()
        {
            if (_disposed) return;
            if (_textFactory != null) _render(_textFactory(_localization));
            else if (_key != null) _render(_localization.Get(_key, ResolveArguments(_arguments)));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _localization.LocaleChanged -= OnLocaleChanged;
        }
    }
}
