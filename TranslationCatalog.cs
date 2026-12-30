using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace RavenfieldRus
{
    internal sealed class TranslationCatalog
    {
        private readonly Dictionary<string, string> entries =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Pattern> patterns = new List<Pattern>();
        private readonly Dictionary<string, string> cache =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Action<string> warn;

        private static readonly Regex WrappedText = new Regex(
            @"^(?<open>(?:<[^/<>][^<>]*>)+)(?<text>[^<>]+)(?<close>(?:</[^<>]+>)+)$",
            RegexOptions.CultureInvariant);

        private sealed class Pattern
        {
            internal Regex Expression;
            internal string Replacement;
            internal readonly Dictionary<int, bool> TranslatedGroups = new Dictionary<int, bool>();
        }

        internal TranslationCatalog(string pluginDirectory, Action<string> warn)
        {
            this.warn = warn;
            Load("Translations.ru.tsv", pluginDirectory, false);
            Load("Patterns.ru.tsv", pluginDirectory, true);
        }

        internal int EntryCount => entries.Count;
        internal int PatternCount => patterns.Count;

        private void Load(string name, string directory, bool regex)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing resource " + name);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    ReadRows(reader, name, regex, false);
            }

            string path = Path.Combine(directory, name);
            if (!File.Exists(path))
                return;

            try
            {
                using (var reader = new StreamReader(path, Encoding.UTF8))
                    ReadRows(reader, path, regex, true);
            }
            catch (IOException error)
            {
                warn("Cannot read " + path + ": " + error.Message);
            }
        }

        private void ReadRows(TextReader reader, string file, bool regex, bool overrideRows)
        {
            var userPatterns = new List<Pattern>();
            string line;
            int number = 0;
            while ((line = reader.ReadLine()) != null)
            {
                number++;
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal))
                    continue;
                int separator = line.IndexOf('\t');
                if (separator <= 0 || separator == line.Length - 1)
                {
                    warn(file + ":" + number + ": expected two tab-separated columns");
                    continue;
                }

                string source = line.Substring(0, separator);
                string value = line.Substring(separator + 1);
                string groupRules = string.Empty;
                if (regex)
                {
                    int groupSeparator = value.IndexOf('\t');
                    if (groupSeparator >= 0)
                    {
                        groupRules = value.Substring(groupSeparator + 1);
                        value = value.Substring(0, groupSeparator);
                    }
                }
                string russian = Unescape(value);
                if (!regex)
                {
                    entries[Normalize(Unescape(source))] = russian;
                    continue;
                }

                try
                {
                    var pattern = new Pattern
                    {
                        Expression = new Regex(source, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30)),
                        Replacement = russian
                    };
                    foreach (string rule in groupRules.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] parts = rule.Trim().Split(':');
                        int group;
                        if (parts.Length != 2 || !int.TryParse(parts[0], out group) || group <= 0
                            || (parts[1] != "text" && parts[1] != "team"))
                            throw new ArgumentException("Invalid capture group rule " + rule);
                        pattern.TranslatedGroups[group] = parts[1] == "team";
                    }
                    if (overrideRows)
                        userPatterns.Add(pattern);
                    else
                        patterns.Add(pattern);
                }
                catch (ArgumentException error)
                {
                    warn(file + ":" + number + ": " + error.Message);
                }
            }
            if (overrideRows)
                patterns.InsertRange(0, userPatterns);
        }

        internal string Translate(string source)
        {
            if (string.IsNullOrEmpty(source) || !HasLatin(source) || source.Length > 12000)
                return source;
            string result;
            if (cache.TryGetValue(source, out result))
                return result;
            result = TranslateUncached(source);
            if (cache.Count < 8192 && source.Length <= 1000)
                cache[source] = result;
            return result;
        }

        private string TranslateUncached(string source)
        {
            string normalized = Normalize(source);
            string translated;
            if (entries.TryGetValue(normalized, out translated))
                return MatchCase(normalized, translated);

            string trimmed = normalized.Trim();
            if (trimmed.Length == 0)
                return source;

            if (entries.TryGetValue(trimmed, out translated))
                return PreserveWhitespace(normalized, trimmed, MatchCase(trimmed, translated));

            // Dialog resources sometimes store a literal backslash-n for an in-game line break.
            string patternInput = trimmed;
            if (trimmed.Contains("\\n"))
            {
                string withNewlines = trimmed.Replace("\\n", "\n");
                if (entries.TryGetValue(withNewlines, out translated))
                    return PreserveWhitespace(normalized, trimmed, MatchCase(withNewlines, translated));
                patternInput = withNewlines;
            }

            Match wrapped = WrappedText.Match(trimmed);
            if (wrapped.Success && entries.TryGetValue(wrapped.Groups["text"].Value, out translated))
            {
                string value = wrapped.Groups["open"].Value
                    + MatchCase(wrapped.Groups["text"].Value, translated) + wrapped.Groups["close"].Value;
                return PreserveWhitespace(normalized, trimmed, value);
            }

            foreach (Pattern pattern in patterns)
            {
                try
                {
                    Match match = pattern.Expression.Match(patternInput);
                    if (match.Success)
                    {
                        string replacement = pattern.Replacement;
                        if (pattern.TranslatedGroups.Count > 0)
                            replacement = Regex.Replace(replacement, @"(?<!\$)\$(\d+)", token =>
                        {
                            int index;
                            if (!int.TryParse(token.Groups[1].Value, out index)
                                || index >= match.Groups.Count)
                                return token.Value;
                            bool team;
                            if (!pattern.TranslatedGroups.TryGetValue(index, out team))
                                return token.Value;
                            string captured = match.Groups[index].Value;
                            string localized = team ? TranslateTeamName(captured) : TranslateExact(captured);
                            return localized.Replace("$", "$$");
                        });
                        return PreserveWhitespace(normalized, trimmed, match.Result(replacement));
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }
            }
            return source;
        }

        private static string PreserveWhitespace(string source, string trimmed, string translation)
        {
            int start = source.IndexOf(trimmed, StringComparison.Ordinal);
            return source.Substring(0, start) + translation + source.Substring(start + trimmed.Length);
        }

        internal string TranslateTeamName(string source)
        {
            string trimmed = source.Trim();
            Match wrapped = WrappedText.Match(trimmed);
            string name = wrapped.Success ? wrapped.Groups["text"].Value : trimmed;
            if (string.Equals(name, "Eagle", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Raven", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Spectator", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Unknown team", StringComparison.OrdinalIgnoreCase))
                return TranslateExact(source);
            return source;
        }

        private string TranslateExact(string source)
        {
            string trimmed = source.Trim();
            string translated;
            if (entries.TryGetValue(trimmed, out translated))
                return PreserveWhitespace(source, trimmed, MatchCase(trimmed, translated));
            Match wrapped = WrappedText.Match(trimmed);
            if (wrapped.Success && entries.TryGetValue(wrapped.Groups["text"].Value, out translated))
                return PreserveWhitespace(source, trimmed, wrapped.Groups["open"].Value
                    + MatchCase(wrapped.Groups["text"].Value, translated) + wrapped.Groups["close"].Value);
            return source;
        }

        internal static string MatchCase(string source, string translation)
        {
            bool upper = false;
            foreach (char value in source)
            {
                if (value >= 'a' && value <= 'z')
                    return translation;
                if (value >= 'A' && value <= 'Z')
                    upper = true;
            }
            return upper ? translation.ToUpperInvariant() : translation;
        }

        private static string Normalize(string value)
        {
            return value.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        internal static bool HasLatin(string value)
        {
            foreach (char c in value)
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                    return true;
            return false;
        }

        internal static bool HasCyrillic(string value)
        {
            if (value != null)
                foreach (char c in value)
                    if (c >= '\u0400' && c <= '\u052f')
                        return true;
            return false;
        }

        internal static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        internal static string Unescape(string value)
        {
            var result = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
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
                else
                    result.Append(c);
            }
            return result.ToString();
        }
    }
}

