using System;
using System.Collections.Generic;

namespace SqlTextComplete.Core.Completion
{
    /// <summary>Qualidade do casamento (menor = melhor).</summary>
    public enum MatchKind
    {
        Exact = 0,
        Prefix = 1,
        WordStart = 2,   // iniciais / CamelCase: "cid" -> CustomerId, "ord_det" -> Order_Details
        Contains = 3,
        None = 99,
    }

    public struct MatchSpan
    {
        public MatchSpan(int start, int length)
        {
            Start = start;
            Length = length;
        }

        public int Start { get; }
        public int Length { get; }
    }

    public static class Matcher
    {
        /// <summary>
        /// Compara o texto digitado com o candidato (sem diferenciar maiúsculas).
        /// Retorna também os trechos a destacar no candidato.
        /// </summary>
        public static MatchKind Match(string candidate, string pattern, List<MatchSpan> highlights = null)
        {
            if (candidate == null)
                return MatchKind.None;
            pattern = NormalizePattern(pattern);
            if (pattern.Length == 0)
                return MatchKind.Prefix;

            // padrão começando com @ ou # só casa com candidatos que também começam assim
            if ((pattern[0] == '@' || pattern[0] == '#') && (candidate.Length == 0 || candidate[0] != pattern[0]))
                return MatchKind.None;

            // "@x"/"#x": se o usuário não digitou o prefixo especial, ignora-o no candidato
            int offset = 0;
            if (candidate.Length > 0 && (candidate[0] == '@' || candidate[0] == '#') && pattern[0] != candidate[0])
            {
                offset = candidate[0] == '@' && candidate.Length > 1 && candidate[1] == '@' ? 2 : 1;
            }
            string cand = offset > 0 ? candidate.Substring(offset) : candidate;

            if (string.Equals(cand, pattern, StringComparison.OrdinalIgnoreCase))
            {
                highlights?.Add(new MatchSpan(offset, pattern.Length));
                return offset == 0 ? MatchKind.Exact : MatchKind.Prefix;
            }

            if (cand.StartsWith(pattern, StringComparison.OrdinalIgnoreCase))
            {
                highlights?.Add(new MatchSpan(offset, pattern.Length));
                return MatchKind.Prefix;
            }

            var ws = new List<MatchSpan>();
            if (WordStartMatch(cand, pattern, ws))
            {
                if (highlights != null)
                    foreach (var s in ws) highlights.Add(new MatchSpan(s.Start + offset, s.Length));
                return MatchKind.WordStart;
            }

            if (pattern.Length >= 2)
            {
                int idx = cand.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    highlights?.Add(new MatchSpan(idx + offset, pattern.Length));
                    return MatchKind.Contains;
                }
            }

            return MatchKind.None;
        }

        public static string NormalizePattern(string pattern)
        {
            if (string.IsNullOrEmpty(pattern))
                return string.Empty;
            if (pattern[0] == '[' || pattern[0] == '"')
                pattern = pattern.Substring(1);
            if (pattern.Length > 0 && (pattern[pattern.Length - 1] == ']' || pattern[pattern.Length - 1] == '"'))
                pattern = pattern.Substring(0, pattern.Length - 1);
            return pattern;
        }

        private static List<int> WordStarts(string s)
        {
            var starts = new List<int>();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!char.IsLetterOrDigit(c))
                    continue;
                if (i == 0) { starts.Add(i); continue; }
                char p = s[i - 1];
                if (!char.IsLetterOrDigit(p)) { starts.Add(i); continue; }                       // após _ . espaço
                if (char.IsUpper(c) && char.IsLower(p)) { starts.Add(i); continue; }            // camelCase
                if (char.IsDigit(c) && !char.IsDigit(p)) { starts.Add(i); continue; }           // Tabela2
                if (char.IsUpper(c) && i + 1 < s.Length && char.IsLower(s[i + 1]) && char.IsUpper(p)) starts.Add(i); // XMLData -> Data
            }
            return starts;
        }

        private static bool WordStartMatch(string cand, string pattern, List<MatchSpan> spans)
        {
            var starts = WordStarts(cand);
            if (starts.Count == 0)
                return false;
            var isStart = new bool[cand.Length + 1];
            foreach (var s in starts) isStart[s] = true;

            // ignora separadores no padrão ("ord_det" == "orddet")
            var pat = new System.Text.StringBuilder();
            foreach (var ch in pattern)
                if (char.IsLetterOrDigit(ch)) pat.Append(ch);
            if (pat.Length == 0)
                return false;

            var matched = new List<int>();
            if (!Dfs(cand, pat.ToString(), 0, 0, starts, isStart, matched, first: true))
                return false;

            // converte posições em trechos contíguos
            int runStart = -1, prev = -2;
            foreach (var m in matched)
            {
                if (m != prev + 1)
                {
                    if (runStart >= 0) spans.Add(new MatchSpan(runStart, prev - runStart + 1));
                    runStart = m;
                }
                prev = m;
            }
            if (runStart >= 0) spans.Add(new MatchSpan(runStart, prev - runStart + 1));
            return true;
        }

        private static bool Dfs(string cand, string pat, int p, int c, List<int> starts, bool[] isStart, List<int> matched, bool first)
        {
            if (p == pat.Length)
                return true;

            // continua dentro da palavra atual
            if (!first && c < cand.Length && !isStart[c] && CharEq(cand[c], pat[p]))
            {
                matched.Add(c);
                if (Dfs(cand, pat, p + 1, c + 1, starts, isStart, matched, false)) return true;
                matched.RemoveAt(matched.Count - 1);
            }

            // pula para o início de uma palavra seguinte
            foreach (var w in starts)
            {
                if (w < c) continue;
                if (!CharEq(cand[w], pat[p])) continue;
                matched.Add(w);
                if (Dfs(cand, pat, p + 1, w + 1, starts, isStart, matched, false)) return true;
                matched.RemoveAt(matched.Count - 1);
            }
            return false;
        }

        private static bool CharEq(char a, char b) => char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
    }
}
