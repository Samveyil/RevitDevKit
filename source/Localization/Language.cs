using System;
using System.Globalization;

namespace RevitDevKit.Localization
{
    // Only our resource classes get the culture, never Revit's thread.
    public static class Language
    {
        public const string Auto = "auto";
        public const string English = "en";
        public const string Russian = "ru";

        private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo(English);
        private static readonly CultureInfo RussianCulture = CultureInfo.GetCultureInfo(Russian);

        public static CultureInfo Culture { get; private set; } = EnglishCulture;

        public static bool IsRussian => Culture.Equals(RussianCulture);

        private static bool _revitIsRussian;

        public static event Action Changed;

        // Anything but "en"/"ru" counts as "auto".
        public static void Apply(bool revitIsRussian, string setting)
        {
            _revitIsRussian = revitIsRussian;
            Culture = Choose(revitIsRussian, setting);

            // Each generated class has its own culture: add new *Strings classes here.
            CoreStrings.Culture = Culture;
            RibbonStrings.Culture = Culture;
            ConsoleStrings.Culture = Culture;
            ScriptEditorStrings.Culture = Culture;
            ExplorerStrings.Culture = Culture;
            SettingsStrings.Culture = Culture;
        }

        public static void Change(string setting)
        {
            var before = Culture;
            Apply(_revitIsRussian, setting);
            if (!Culture.Equals(before)) Core.Events.RaiseEach(Changed, CoreStrings.LanguageChangeFailed);
        }

        // "1 error", "3 errors". Russian has separate forms for 2-4 and 5+.
        public static string Count(int n, string one, string few, string many)
        {
            var form = many;
            if (IsRussian)
            {
                var tens = n % 100;
                var ones = n % 10;
                if (tens < 11 || tens > 14)
                {
                    if (ones == 1) form = one;
                    else if (ones >= 2 && ones <= 4) form = few;
                }
            }
            else if (n == 1)
            {
                form = one;
            }

            return string.Format(form, n);
        }

        public static CultureInfo Choose(bool revitIsRussian, string setting)
        {
            if (string.Equals(setting, English, StringComparison.OrdinalIgnoreCase)) return EnglishCulture;
            if (string.Equals(setting, Russian, StringComparison.OrdinalIgnoreCase)) return RussianCulture;
            return revitIsRussian ? RussianCulture : EnglishCulture;
        }
    }
}
