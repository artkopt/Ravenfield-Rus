using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RavenfieldRus.Build
{
    internal static class Program
    {
        private static readonly UTF8Encoding Utf8 = new(false);

        private static int Main(string[] args)
        {
            if (args.Length != 2)
            {
                Console.Error.WriteLine("Usage: Ravenfield-Rus.Build <repository> <RavenfieldRus.txt>");
                return 1;
            }

            try
            {
                string repository = Path.GetFullPath(args[0]);
                string output = Path.GetFullPath(args[1]);
                var dictionary = ReadDictionary(Path.Combine(repository, "Translations.ru.tsv"));
                var patterns = ReadPatterns(Path.Combine(repository, "Patterns.ru.tsv"));
                var lua = new StringBuilder("behaviour(\"RavenfieldRus\")\n\n");
                lua.AppendLine("-- Generated from Translations.ru.tsv and Patterns.ru.tsv.");
                lua.AppendLine("local dictionary = {");
                foreach (var entry in dictionary.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    lua.Append("    [").Append(Quote(entry.Key)).Append("] = { ")
                        .Append(Quote(entry.Value)).Append(", ")
                        .Append(Quote(entry.Value.ToUpperInvariant())).AppendLine(" },");
                }
                lua.AppendLine("}");
                lua.AppendLine("local patterns = {");
                foreach (var pattern in patterns)
                {
                    lua.Append("    { ").Append(Quote(pattern.Expression)).Append(", ")
                        .Append(Quote(pattern.Replacement)).Append(", { ");
                    foreach (var group in pattern.Groups)
                        lua.Append('[').Append(group.Key).Append("] = ").Append(Quote(group.Value)).Append(", ");
                    lua.AppendLine("} },");
                }
                lua.AppendLine("}");
                lua.AppendLine();
                lua.AppendLine("-- Noto Sans font copyright and license (embedded for Workshop distribution):");
                lua.AppendLine("--[=[");
                lua.AppendLine(File.ReadAllText(Path.Combine(repository, "Workshop", "Fonts", "OFL.txt"), Utf8));
                lua.AppendLine("]=]");
                lua.Append(File.ReadAllText(Path.Combine(repository, "Workshop", "RavenfieldRus.lua"), Utf8));
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, lua.ToString(), Utf8);
                Console.WriteLine($"Generated {dictionary.Count} translations and {patterns.Count} patterns in {output}.");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        private sealed record Pattern(string Expression, string Replacement, Dictionary<int, string> Groups);

        private static IEnumerable<(string[] Values, int Number)> Rows(string file, int maximumColumns)
        {
            int number = 0;
            foreach (string line in File.ReadLines(file, Utf8))
            {
                number++;
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal))
                    continue;

                string[] columns = line.Split('\t');
                if (columns.Length < 2 || columns.Length > maximumColumns
                    || string.IsNullOrEmpty(columns[0]) || string.IsNullOrEmpty(columns[1]))
                    throw new FormatException($"{file}:{number}: invalid TSV row.");
                yield return (columns, number);
            }
        }

        private static Dictionary<string, string> ReadDictionary(string file)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in Rows(file, 2))
            {
                string key = Unescape(row.Values[0]).Replace("\r\n", "\n").Replace('\r', '\n');
                values[LowerAscii(key)] = Unescape(row.Values[1]);
            }
            return values;
        }

        private static List<Pattern> ReadPatterns(string file)
        {
            var patterns = new List<Pattern>();
            foreach (var row in Rows(file, 3))
            {
                string expression = row.Values[0];
                var regex = new Regex(expression, RegexOptions.CultureInvariant);
                if (!expression.StartsWith("^", StringComparison.Ordinal) || !expression.EndsWith("$", StringComparison.Ordinal))
                    throw new FormatException($"{file}:{row.Number}: patterns must be anchored.");

                var groups = new Dictionary<int, string>();
                if (row.Values.Length == 3)
                {
                    foreach (string rule in row.Values[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] parts = rule.Trim().Split(':');
                        if (parts.Length != 2 || !int.TryParse(parts[0], out int group) || group <= 0
                            || !regex.GetGroupNumbers().Contains(group) || (parts[1] != "text" && parts[1] != "team"))
                            throw new FormatException($"{file}:{row.Number}: invalid capture rule '{rule}'.");
                        groups.Add(group, parts[1]);
                    }
                }
                string replacement = Unescape(row.Values[1]);
                foreach (Match token in Regex.Matches(replacement, @"\$(\d+)"))
                {
                    if (!int.TryParse(token.Groups[1].Value, out int index) || index <= 0 || !regex.GetGroupNumbers().Contains(index))
                        throw new FormatException($"{file}:{row.Number}: unknown replacement group.");
                }
                patterns.Add(new Pattern(ConvertPattern(expression), replacement, groups));
            }
            return patterns;
        }

        // Maps the regular-expression subset used by the shared TSV to Lua 5.2 patterns.
        // Unsupported constructs fail the build so new rules cannot silently change meaning.
        private static string ConvertPattern(string expression)
        {
            var result = new StringBuilder();
            bool inClass = false;
            for (int i = 0; i < expression.Length; i++)
            {
                char character = expression[i];
                if (character == '\\')
                {
                    if (++i == expression.Length)
                        throw new FormatException("Incomplete escape: " + expression);
                    char escaped = expression[i];
                    switch (escaped)
                    {
                        case 'd': result.Append("%d"); break;
                        case 's': result.Append("%s"); break;
                        case 'w': result.Append("%w"); break;
                        case 'n': result.Append('\n'); break;
                        case 'r': result.Append('\r'); break;
                        case 't': result.Append('\t'); break;
                        case '\\': result.Append('\\'); break;
                        case '.': case '(': case ')': case '[': case ']':
                        case '-': case '*': case '+': case '?': case '^': case '$': case '%':
                            result.Append('%').Append(escaped); break;
                        default: throw new FormatException("Unsupported regex escape: " + expression);
                    }
                    continue;
                }

                if (character == '[' && !inClass)
                {
                    inClass = true;
                    result.Append(character);
                    continue;
                }
                if (character == ']' && inClass)
                {
                    inClass = false;
                    result.Append(character);
                    continue;
                }
                if (inClass)
                {
                    if (character == '%') result.Append('%');
                    result.Append(character);
                    continue;
                }

                if (character == '|' || character == '{' || character == '}'
                    || (character == '(' && i + 1 < expression.Length && expression[i + 1] == '?')
                    || (character == '?' && i > 0 && "*+?)".Contains(expression[i - 1])))
                    throw new FormatException("Unsupported regex construct: " + expression);

                if (character == '.')
                    result.Append("[^\n]");
                else if (character == '-' || character == '%')
                    result.Append('%').Append(character);
                else
                    result.Append(character);
            }

            if (inClass)
                throw new FormatException("Unclosed character class: " + expression);
            return result.ToString();
        }

        private static string LowerAscii(string value) =>
            new(value.Select(c => c >= 'A' && c <= 'Z' ? (char)(c + 'a' - 'A') : c).ToArray());

        private static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            foreach (char character in value)
            {
                switch (character)
                {
                    case '"': result.Append("\\\""); break;
                    case '\\': result.Append("\\\\"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default:
                        if (character < 32)
                            result.Append('\\').Append(((int)character).ToString("D3", CultureInfo.InvariantCulture));
                        else
                            result.Append(character);
                        break;
                }
            }
            return result.Append('"').ToString();
        }

        private static string Unescape(string value)
        {
            var result = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (character != '\\' || i + 1 == value.Length)
                {
                    result.Append(character);
                    continue;
                }
                char next = value[++i];
                switch (next)
                {
                    case 'n': result.Append('\n'); break;
                    case 'r': result.Append('\r'); break;
                    case 't': result.Append('\t'); break;
                    case '\\': result.Append('\\'); break;
                    default: result.Append('\\').Append(next); break;
                }
            }
            return result.ToString();
        }
    }
}
