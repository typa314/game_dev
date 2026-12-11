using System;

namespace Game.Core.Localization
{
    public static class UiFeedbackFormatter
    {
        public static string Render(ILocalizationService localization, string message, bool success)
        {
            if (localization == null) throw new ArgumentNullException(nameof(localization));
            message = message ?? string.Empty;
            string key = "feedback/" + message;
            if (localization.Has(key) || localization.Has(key, localization.FallbackLocale)) return localization.Get(key);
            const string levelPrefix = "Level Up! New Level: ";
            const string advancePrefix = "Advance Succeeded! Tier: ";
            if (success && message.StartsWith(levelPrefix, StringComparison.Ordinal))
                return localization.Get("ui.feedback.level", message.Substring(levelPrefix.Length));
            if (success && message.StartsWith(advancePrefix, StringComparison.Ordinal))
                return localization.Get("ui.feedback.advance", message.Substring(advancePrefix.Length));
            return localization.Get(success ? "ui.feedback.success" : "ui.feedback.failure");
        }
    }
}
