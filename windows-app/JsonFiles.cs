using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BirthdayReminder
{
    internal static class JsonFiles
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static string ReadText(string path)
        {
            return Decode(File.ReadAllBytes(path));
        }

        public static string Decode(byte[] bytes)
        {
            int start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
            return Utf8.GetString(bytes, start, bytes.Length - start);
        }

        public static bool SameValue(object first, object second)
        {
            var left = first as Dictionary<string, object>;
            var right = second as Dictionary<string, object>;
            if (left != null && right != null)
            {
                if (left.Count != right.Count)
                    return false;
                foreach (var field in left)
                {
                    object value;
                    if (!right.TryGetValue(field.Key, out value) || !SameValue(field.Value, value))
                        return false;
                }
                return true;
            }

            var leftItems = first as List<object>;
            var rightItems = second as List<object>;
            if (leftItems != null && rightItems != null)
            {
                if (leftItems.Count != rightItems.Count)
                    return false;
                for (int i = 0; i < leftItems.Count; i++)
                    if (!SameValue(leftItems[i], rightItems[i]))
                        return false;
                return true;
            }
            return Equals(first, second);
        }

        public static object Parse(string text)
        {
            return new JsonReader(text).ReadDocument();
        }

        public static void Save(string path, object value)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 100 };
            Write(path, serializer.Serialize(value) + Environment.NewLine, true);
        }

        public static void Write(string path, string contents, bool replace)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Utf8.GetBytes(contents);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (replace && File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public static object Field(IDictionary<string, object> obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value : null;
        }

        public static Dictionary<string, object> Object(IDictionary<string, object> obj, string key)
        {
            return Field(obj, key) as Dictionary<string, object>;
        }

        public static string Text(IDictionary<string, object> obj, string key)
        {
            return Field(obj, key) as string;
        }

        public static List<object> Array(IDictionary<string, object> obj, string key)
        {
            return Field(obj, key) as List<object>;
        }

        public static int? Integer(IDictionary<string, object> obj, string key)
        {
            object value = Field(obj, key);
            if (value is long && (long)value >= int.MinValue && (long)value <= int.MaxValue)
                return (int)(long)value;
            if (value is decimal)
            {
                decimal number = (decimal)value;
                if (number >= int.MinValue && number <= int.MaxValue && number == decimal.Truncate(number))
                    return (int)number;
            }
            return value as int?;
        }

        private sealed class JsonReader
        {
            private static readonly Regex Number = new Regex(
                @"\G-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?",
                RegexOptions.CultureInvariant);
            private readonly string text;
            private int position;

            public JsonReader(string text) { this.text = text; }

            public object ReadDocument()
            {
                object value = Value(0);
                SkipSpace();
                if (position != text.Length)
                    throw Invalid("Errors.JsonExpectedEnd");
                return value;
            }

            private object Value(int depth)
            {
                if (depth > 100)
                    throw Invalid("Errors.JsonTooDeep");
                SkipSpace();
                if (position == text.Length)
                    throw Invalid("Errors.JsonExpectedValue");
                switch (text[position])
                {
                    case '{': return ObjectValue(depth + 1);
                    case '[': return ArrayValue(depth + 1);
                    case '"': return StringValue();
                    case 't': return Literal("true", true);
                    case 'f': return Literal("false", false);
                    case 'n': return Literal("null", null);
                    default:
                        Match token = Number.Match(text, position);
                        if (!token.Success)
                            throw Invalid("Errors.JsonExpectedValue");
                        position += token.Length;
                        long integer;
                        if (long.TryParse(token.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out integer))
                            return integer;
                        decimal real;
                        if (decimal.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out real))
                            return real;
                        return double.Parse(token.Value, CultureInfo.InvariantCulture);
                }
            }

            private Dictionary<string, object> ObjectValue(int depth)
            {
                position++;
                var fields = new Dictionary<string, object>(StringComparer.Ordinal);
                if (!Take('}'))
                {
                    do
                    {
                        SkipSpace();
                        string key = StringValue();
                        Expect(':');
                        fields[key] = Value(depth);
                    } while (Take(','));
                    Expect('}');
                }
                return fields;
            }

            private List<object> ArrayValue(int depth)
            {
                position++;
                var items = new List<object>();
                if (!Take(']'))
                {
                    do { items.Add(Value(depth)); } while (Take(','));
                    Expect(']');
                }
                return items;
            }

            private string StringValue()
            {
                Expect('"');
                var value = new StringBuilder();
                while (position < text.Length)
                {
                    char character = text[position++];
                    if (character == '"')
                        return value.ToString();
                    if (character < ' ')
                        throw Invalid("Errors.JsonControlCharacter");
                    if (character != '\\')
                    {
                        value.Append(character);
                        continue;
                    }
                    if (position == text.Length)
                        break;
                    switch (text[position++])
                    {
                        case '"': value.Append('"'); break;
                        case '\\': value.Append('\\'); break;
                        case '/': value.Append('/'); break;
                        case 'b': value.Append('\b'); break;
                        case 'f': value.Append('\f'); break;
                        case 'n': value.Append('\n'); break;
                        case 'r': value.Append('\r'); break;
                        case 't': value.Append('\t'); break;
                        case 'u':
                            ushort hex;
                            if (text.Length - position < 4 || !ushort.TryParse(text.Substring(position, 4),
                                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hex))
                                throw Invalid("Errors.JsonUnicodeEscape");
                            value.Append((char)hex);
                            position += 4;
                            break;
                        default: throw Invalid("Errors.JsonStringEscape");
                    }
                }
                throw Invalid("Errors.JsonUnterminatedString");
            }

            private object Literal(string word, object result)
            {
                if (text.Length - position < word.Length || string.CompareOrdinal(text, position, word, 0, word.Length) != 0)
                    throw Invalid("Errors.JsonLiteral");
                position += word.Length;
                return result;
            }

            private bool Take(char token)
            {
                SkipSpace();
                if (position == text.Length || text[position] != token)
                    return false;
                position++;
                return true;
            }

            private void Expect(char token)
            {
                if (!Take(token))
                    throw Invalid("Errors.JsonExpectedToken", token);
            }

            private void SkipSpace()
            {
                while (position < text.Length && " \t\r\n".IndexOf(text[position]) >= 0)
                    position++;
            }

            private FormatException Invalid(string key, char? token = null)
            {
                return new UiFormatException(key, position, token);
            }
        }
    }
}
