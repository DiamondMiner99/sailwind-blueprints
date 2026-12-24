using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace ShipBlueprints.Data
{
    /// <summary>
    /// Reads and writes plain classes with public fields as JSON.
    ///
    /// Unity's JsonUtility is not used because it silently leaves out every field whose type is a class
    /// from a plugin DLL, or a list of one: it only knows the serializable classes of the assemblies the
    /// game was built with. It wrote blueprints with a name and a date and no parts or sails.
    ///
    /// Handles string, bool, int, float, double, enums, lists and arrays of these, and nested classes
    /// with a parameterless constructor. A key the class does not have is ignored, and a field the text
    /// does not have (or has as null) keeps the value its initializer gave it.
    /// </summary>
    internal static class Json
    {
        private const int MaxDepth = 32;

        // ---------------------------------------------------------------- writing

        /// <summary>Compact leaves out the line breaks and indentation.</summary>
        public static string Write(object value, bool compact = false)
        {
            var text = new StringBuilder();
            WriteValue(text, value, 0, compact);
            return text.ToString();
        }

        private static void WriteValue(StringBuilder text, object value, int depth, bool compact)
        {
            if (depth > MaxDepth) throw new FormatException("JSON nested too deeply to write.");

            if (value == null) text.Append("null");
            else if (value is string s) WriteString(text, s);
            else if (value is bool b) text.Append(b ? "true" : "false");
            else if (value is int i) text.Append(i.ToString(CultureInfo.InvariantCulture));
            else if (value is float f) WriteNumber(text, f, f.ToString("R", CultureInfo.InvariantCulture));
            else if (value is double d) WriteNumber(text, d, d.ToString("R", CultureInfo.InvariantCulture));
            else if (value is Enum) text.Append(Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
            else if (value is IList list) WriteList(text, list, depth, compact);
            else if (value.GetType().IsClass) WriteObject(text, value, depth, compact);
            else throw new FormatException("JSON cannot hold a " + value.GetType().FullName + ".");
        }

        private static void WriteNumber(StringBuilder text, double value, string written)
        {
            text.Append(double.IsNaN(value) || double.IsInfinity(value) ? "0" : written);
        }

        private static void WriteObject(StringBuilder text, object value, int depth, bool compact)
        {
            text.Append('{');
            bool first = true;
            foreach (FieldInfo field in Fields(value.GetType()))
            {
                if (!first) text.Append(',');
                first = false;
                NewLine(text, depth + 1, compact);
                WriteString(text, field.Name);
                text.Append(compact ? ":" : ": ");
                WriteValue(text, field.GetValue(value), depth + 1, compact);
            }
            if (!first) NewLine(text, depth, compact);
            text.Append('}');
        }

        private static void WriteList(StringBuilder text, IList list, int depth, bool compact)
        {
            text.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) text.Append(',');
                NewLine(text, depth + 1, compact);
                WriteValue(text, list[i], depth + 1, compact);
            }
            if (list.Count > 0) NewLine(text, depth, compact);
            text.Append(']');
        }

        private static void NewLine(StringBuilder text, int depth, bool compact)
        {
            if (!compact) text.Append('\n').Append(' ', depth * 4);
        }

        private static void WriteString(StringBuilder text, string value)
        {
            text.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': text.Append("\\\""); break;
                    case '\\': text.Append("\\\\"); break;
                    case '\n': text.Append("\\n"); break;
                    case '\r': text.Append("\\r"); break;
                    case '\t': text.Append("\\t"); break;
                    default:
                        // Lone halves of a surrogate pair are escaped too: UTF-8 cannot hold them.
                        if (c < ' ' || char.IsSurrogate(c)) text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else text.Append(c);
                        break;
                }
            }
            text.Append('"');
        }

        // ---------------------------------------------------------------- reading

        /// <summary>The text as Dictionary, List, string, double, bool and null. Throws FormatException.</summary>
        public static object Parse(string text)
        {
            var parser = new Parser(text ?? "");
            return parser.Whole();
        }

        /// <summary>Fills a new T from what Parse returned for an object. Throws FormatException.</summary>
        public static T To<T>(object parsed) where T : class
        {
            return parsed is Dictionary<string, object> ? (T)Bind(parsed, typeof(T), typeof(T).Name) : null;
        }

        private static object Bind(object parsed, Type type, string where)
        {
            if (parsed == null)
            {
                if (type.IsValueType) return Activator.CreateInstance(type);
                return null;
            }

            if (type == typeof(string) && parsed is string) return parsed;
            if (type == typeof(bool) && parsed is bool) return parsed;
            if (parsed is double number)
            {
                if (type == typeof(double)) return number;
                if (type == typeof(float))
                {
                    if (Math.Abs(number) > float.MaxValue) throw new FormatException(where + ": number out of range.");
                    return (float)number;
                }
                if (type == typeof(int) || type.IsEnum)
                {
                    if (number < int.MinValue || number > int.MaxValue) throw new FormatException(where + ": number out of range.");
                    return type.IsEnum ? Enum.ToObject(type, (int)number) : (object)(int)number;
                }
            }

            if (parsed is List<object> items)
            {
                if (type.IsArray)
                {
                    Type element = type.GetElementType();
                    Array array = Array.CreateInstance(element, items.Count);
                    for (int i = 0; i < items.Count; i++) array.SetValue(Bind(items[i], element, where + "[" + i + "]"), i);
                    return array;
                }
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
                {
                    Type element = type.GetGenericArguments()[0];
                    var list = (IList)Activator.CreateInstance(type);
                    for (int i = 0; i < items.Count; i++) list.Add(Bind(items[i], element, where + "[" + i + "]"));
                    return list;
                }
            }

            if (parsed is Dictionary<string, object> map && type.IsClass && type != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(type))
            {
                object made = Activator.CreateInstance(type);
                foreach (FieldInfo field in Fields(type))
                {
                    if (map.TryGetValue(field.Name, out object value) && value != null)
                        field.SetValue(made, Bind(value, field.FieldType, where + "." + field.Name));
                }
                return made;
            }

            throw new FormatException($"{where}: expected {type.Name}.");
        }

        private static FieldInfo[] Fields(Type type)
        {
            return type.GetFields(BindingFlags.Public | BindingFlags.Instance);
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _at;

            public Parser(string text)
            {
                _text = text;
                // File.ReadAllText strips a byte order mark; text from anywhere else may still have one.
                if (_text.Length > 0 && _text[0] == '﻿') _at = 1;
            }

            public object Whole()
            {
                object value = Value(0);
                Space();
                if (_at < _text.Length) throw Bad("text after the end");
                return value;
            }

            private FormatException Bad(string what) => new FormatException($"Not valid JSON: {what} at character {_at}.");

            private void Space()
            {
                while (_at < _text.Length && (_text[_at] == ' ' || _text[_at] == '\t' || _text[_at] == '\n' || _text[_at] == '\r')) _at++;
            }

            private char Peek()
            {
                Space();
                if (_at >= _text.Length) throw Bad("the text ends early");
                return _text[_at];
            }

            private void Expect(char c)
            {
                if (Peek() != c) throw Bad($"expected '{c}'");
                _at++;
            }

            private object Value(int depth)
            {
                if (depth > MaxDepth) throw Bad("nested too deeply");
                char c = Peek();
                if (c == '{') return Object(depth);
                if (c == '[') return List(depth);
                if (c == '"') return String();
                if (Word("true")) return true;
                if (Word("false")) return false;
                if (Word("null")) return null;
                return Number();
            }

            private bool Word(string word)
            {
                if (string.CompareOrdinal(_text, _at, word, 0, word.Length) != 0) return false;
                _at += word.Length;
                return true;
            }

            private Dictionary<string, object> Object(int depth)
            {
                var map = new Dictionary<string, object>();
                Expect('{');
                if (Peek() == '}') { _at++; return map; }
                while (true)
                {
                    if (Peek() != '"') throw Bad("expected a name");
                    string key = String();
                    Expect(':');
                    map[key] = Value(depth + 1);
                    if (Peek() == ',') { _at++; continue; }
                    Expect('}');
                    return map;
                }
            }

            private List<object> List(int depth)
            {
                var list = new List<object>();
                Expect('[');
                if (Peek() == ']') { _at++; return list; }
                while (true)
                {
                    list.Add(Value(depth + 1));
                    if (Peek() == ',') { _at++; continue; }
                    Expect(']');
                    return list;
                }
            }

            private string String()
            {
                _at++;
                var text = new StringBuilder();
                while (true)
                {
                    if (_at >= _text.Length) throw Bad("a string is not closed");
                    char c = _text[_at++];
                    if (c == '"') return text.ToString();
                    if (c != '\\') { text.Append(c); continue; }

                    if (_at >= _text.Length) throw Bad("a string is not closed");
                    char escape = _text[_at++];
                    switch (escape)
                    {
                        case '"': case '\\': case '/': text.Append(escape); break;
                        case 'b': text.Append('\b'); break;
                        case 'f': text.Append('\f'); break;
                        case 'n': text.Append('\n'); break;
                        case 'r': text.Append('\r'); break;
                        case 't': text.Append('\t'); break;
                        case 'u':
                            if (_at + 4 > _text.Length || !ushort.TryParse(_text.Substring(_at, 4), NumberStyles.AllowHexSpecifier,
                                CultureInfo.InvariantCulture, out ushort code))
                                throw Bad("a bad \\u escape");
                            text.Append((char)code);
                            _at += 4;
                            break;
                        default: throw Bad("a bad escape");
                    }
                }
            }

            private object Number()
            {
                int start = _at;
                while (_at < _text.Length && "+-.0123456789eE".IndexOf(_text[_at]) >= 0) _at++;
                if (_at == start || !double.TryParse(_text.Substring(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    || double.IsInfinity(value))
                {
                    _at = start;
                    throw Bad("expected a value");
                }
                return value;
            }
        }
    }
}
