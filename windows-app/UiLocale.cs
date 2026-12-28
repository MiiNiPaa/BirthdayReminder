using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;

namespace BirthdayReminder
{
    internal sealed class UiLocale
    {
        public const string English = "EN-US";
        private static readonly Regex LanguageCode = new Regex(@"\A[A-Z]{2,8}(-[A-Z0-9]{1,8})*\z", RegexOptions.CultureInvariant);
        public static readonly UiLocale BuiltIn = new UiLocale(null, English);

        private readonly Dictionary<string, object> current;
        private readonly Dictionary<string, object> english;
        public readonly CultureInfo Culture;
        public readonly List<string> Issues = new List<string>();

        public UiLocale(string folder, string language)
        {
            string code = NormalizeCode(language);
            Culture = DisplayCulture(code);
            if (folder == null)
                return;

            var failures = new List<KeyValuePair<string, Exception>>();
            english = Read(folder, English, failures);
            if (code != English)
                current = Read(folder, code, failures);
            foreach (var failure in failures)
                Issues.Add(Text("Locale.FileError", failure.Key, Message(failure.Value)));
        }

        public static string NormalizeCode(string language)
        {
            string code = (language ?? "").Trim().ToUpperInvariant();
            return LanguageCode.IsMatch(code) ? code : English;
        }

        public static IEnumerable<string> AvailableLanguages(string folder)
        {
            var result = new SortedSet<string>(StringComparer.Ordinal);
            if (!Directory.Exists(folder))
                return result;
            try
            {
                foreach (string path in Directory.GetFiles(folder, "*.json"))
                {
                    string code = Path.GetFileNameWithoutExtension(path).ToUpperInvariant();
                    if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase) && LanguageCode.IsMatch(code))
                        result.Add(code);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return result;
        }

        public string LanguageLabel(string code)
        {
            CultureInfo language = TryCulture(code);
            return language == null ? code : Text("Locale.LanguageLabel", language.NativeName, code);
        }

        public string Text(string key, params object[] arguments)
        {
            string value;
            if (TryFormat(JsonFiles.Text(current, key), arguments, out value)
                || TryFormat(JsonFiles.Text(english, key), arguments, out value))
                return value;
            return TryFormat(UiText.Defaults[key], arguments, out value) ? value : UiText.Defaults[key];
        }

        public string Message(Exception error)
        {
            var translated = error as UiFormatException;
            return translated == null ? error.Message : Text(translated.Key, translated.Arguments);
        }

        private bool TryFormat(string template, object[] arguments, out string result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(template))
                return false;
            try
            {
                result = arguments.Length == 0 ? template : string.Format(Culture, template, arguments);
                return true;
            }
            catch (FormatException) { return false; }
        }

        private static CultureInfo TryCulture(string code)
        {
            try { return CultureInfo.GetCultureInfo(code); }
            catch (CultureNotFoundException) { return null; }
        }

        private static CultureInfo DisplayCulture(string code)
        {
            CultureInfo culture = TryCulture(code);
            if (culture == null)
                return CultureInfo.GetCultureInfo(English);
            if (culture.Calendar is GregorianCalendar)
                return culture;

            // Catalog birthdays and the scheduler always use Gregorian dates.
            foreach (Calendar calendar in culture.OptionalCalendars)
            {
                if (!(calendar is GregorianCalendar))
                    continue;
                var display = (CultureInfo)culture.Clone();
                display.DateTimeFormat.Calendar = calendar;
                return CultureInfo.ReadOnly(display);
            }
            return culture;
        }

        private static Dictionary<string, object> Read(string folder, string code, List<KeyValuePair<string, Exception>> failures)
        {
            string path = Path.Combine(folder, code + ".json");
            try
            {
                var strings = JsonFiles.Parse(JsonFiles.ReadText(path)) as Dictionary<string, object>;
                if (strings == null)
                    throw new UiFormatException("Locale.ExpectedObject");
                return strings;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is SecurityException
                    || error is FormatException || error is ArgumentException || error is OverflowException))
                    throw;
                failures.Add(new KeyValuePair<string, Exception>(path, error));
                return null;
            }
        }
    }

    internal sealed class UiFormatException : FormatException
    {
        public readonly string Key;
        public readonly object[] Arguments;

        public UiFormatException(string key, params object[] arguments) : base(UiLocale.BuiltIn.Text(key, arguments))
        {
            Key = key;
            Arguments = arguments;
        }
    }
}
