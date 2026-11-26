using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Parsing;

namespace SqlTextComplete.Core.Completion
{
    public static class IdentifierHelper
    {
        /// <summary>Coloca entre colchetes se o nome não for um identificador regular.</summary>
        public static string Quote(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "[]";
            if (NeedsQuoting(name))
                return "[" + name.Replace("]", "]]") + "]";
            return name;
        }

        public static bool NeedsQuoting(string name)
        {
            if (string.IsNullOrEmpty(name))
                return true;
            char f = name[0];
            if (!(char.IsLetter(f) || f == '_' || f == '#' || f == '@'))
                return true;
            for (int i = 1; i < name.Length; i++)
            {
                char c = name[i];
                if (!(char.IsLetterOrDigit(c) || c == '_' || c == '#' || c == '@' || c == '$'))
                    return true;
            }
            return SqlKeywords.Reserved.Contains(name);
        }

        public static string Bracket(string name) => "[" + (name ?? "").Replace("]", "]]") + "]";

        /// <summary>
        /// True quando o texto de uma sessão de completação já não é uma única palavra: o usuário digitou espaço,
        /// operador ou outra palavra (ex.: a lista aberta em "SELECT" e o texto virou "SELECT * FROM ven").
        /// Dentro de colchetes/aspas ainda abertos, espaços fazem parte do nome.
        /// </summary>
        public static bool IsWordBroken(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            char open = text[0];
            if (open == '[' || open == '"')
            {
                char close = open == '[' ? ']' : '"';
                for (int i = 1; i < text.Length; i++)
                {
                    if (text[i] == '\r' || text[i] == '\n')
                        return true;
                    if (text[i] != close)
                        continue;
                    if (i + 1 < text.Length && text[i + 1] == close) { i++; continue; } // ]] ou "" escapado
                    return i != text.Length - 1; // algo depois do fechamento
                }
                return false; // ainda digitando o nome delimitado
            }
            foreach (char ch in text)
                if (!SqlTokenizer.IsIdentifierPart(ch))
                    return true;
            return false;
        }

        /// <summary>
        /// Encontra o trecho da "palavra" sob o cursor: [início, fim). Inclui '[' inicial e ']' final de identificadores entre colchetes.
        /// </summary>
        public static void FindWordSpan(string text, int caret, out int start, out int end)
        {
            caret = Math.Max(0, Math.Min(caret, text?.Length ?? 0));
            start = caret;
            end = caret;
            if (string.IsNullOrEmpty(text))
                return;

            while (start > 0 && SqlTokenizer.IsIdentifierPart(text[start - 1]))
                start--;

            bool bracket = false;
            if (start > 0 && text[start - 1] == '[')
            {
                start--;
                bracket = true;
            }
            else
            {
                // dentro de "[Nome Com Espaço" -> volta até o '[' na mesma linha, se não fechado
                int k = start - 1;
                while (k >= 0 && text[k] != '[' && text[k] != ']' && text[k] != '\n' && text[k] != '.' && text[k] != ',' && text[k] != '(')
                    k--;
                if (k >= 0 && text[k] == '[' && start - k < 128 && caret - k > 1)
                {
                    start = k;
                    bracket = true;
                }
            }

            while (end < text.Length && SqlTokenizer.IsIdentifierPart(text[end]))
                end++;
            if (bracket && end < text.Length && text[end] == ']')
                end++;
        }

        /// <summary>
        /// Lê o qualificador antes de um '.' (ex.: "db.dbo." -> ["db","dbo"]). <paramref name="dotIndex"/> é a posição do último '.'.
        /// </summary>
        public static List<string> ReadQualifierBackward(string text, int dotIndex, out int qualifierStart)
        {
            var parts = new List<string>();
            qualifierStart = dotIndex;
            int pos = dotIndex; // text[pos] == '.'
            int guard = 0;
            while (pos >= 0 && text[pos] == '.' && guard++ < 4)
            {
                int i = pos - 1;
                string part;
                if (i >= 0 && text[i] == ']')
                {
                    int k = i - 1;
                    while (k >= 0 && text[k] != '[' && text[k] != '\n') k--;
                    if (k < 0 || text[k] != '[') break;
                    part = text.Substring(k + 1, i - k - 1).Replace("]]", "]");
                    i = k - 1;
                    qualifierStart = k;
                }
                else if (i >= 0 && text[i] == '"')
                {
                    int k = i - 1;
                    while (k >= 0 && text[k] != '"' && text[k] != '\n') k--;
                    if (k < 0 || text[k] != '"') break;
                    part = text.Substring(k + 1, i - k - 1);
                    i = k - 1;
                    qualifierStart = k;
                }
                else
                {
                    int k = i;
                    while (k >= 0 && SqlTokenizer.IsIdentifierPart(text[k])) k--;
                    part = text.Substring(k + 1, i - k);
                    if (part.Length == 0 && !(i >= 0 && text[i] == '.'))
                        break; // nada antes do ponto (ex.: " .x") -> sem qualificador
                    if (part.Length > 0 && char.IsDigit(part[0]))
                        return new List<string>(); // número decimal, não é qualificador
                    qualifierStart = k + 1;
                    i = k;
                }
                parts.Insert(0, part);
                pos = i;
            }
            return parts;
        }

        /// <summary>Gera um alias curto (Customers -> c, SalesOrderHeader -> soh), único e não reservado.</summary>
        public static string GenerateAlias(string objectName, ICollection<string> existing)
        {
            if (string.IsNullOrEmpty(objectName))
                return null;
            string name = objectName.TrimStart('#', '@');
            if (name.Length == 0) name = "t";

            var words = SplitWords(name);
            var sb = new StringBuilder();
            foreach (var w in words)
                if (w.Length > 0 && char.IsLetter(w[0])) sb.Append(char.ToLowerInvariant(w[0]));
            string candidate = sb.Length > 0 ? sb.ToString() : "t";
            if (candidate.Length > 4) candidate = candidate.Substring(0, 4);

            bool Taken(string a) =>
                SqlKeywords.NotAlias.Contains(a) || existing.Any(e => string.Equals(e, a, StringComparison.OrdinalIgnoreCase));

            if (!Taken(candidate))
                return candidate;

            // palavra reservada (ex.: "is", "in"): tenta as primeiras letras da primeira palavra
            if (SqlKeywords.NotAlias.Contains(candidate) && words.Count > 0)
            {
                var w0 = words[0].ToLowerInvariant();
                for (int len = 2; len <= Math.Min(3, w0.Length); len++)
                {
                    var c = w0.Substring(0, len);
                    if (!Taken(c)) return c;
                }
            }

            // já usado: sufixo numérico (c, c1, c2...)
            for (int n = 1; n < 100; n++)
            {
                var c = candidate + n;
                if (!Taken(c)) return c;
            }
            return candidate + "_x";
        }

        public static List<string> SplitWords(string s)
        {
            var words = new List<string>();
            var cur = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!char.IsLetterOrDigit(c))
                {
                    if (cur.Length > 0) { words.Add(cur.ToString()); cur.Clear(); }
                    continue;
                }
                if (cur.Length > 0)
                {
                    char p = s[i - 1];
                    bool boundary = (char.IsUpper(c) && char.IsLower(p)) ||
                                    (char.IsDigit(c) != char.IsDigit(p)) ||
                                    (char.IsUpper(c) && char.IsUpper(p) && i + 1 < s.Length && char.IsLower(s[i + 1]));
                    if (boundary) { words.Add(cur.ToString()); cur.Clear(); }
                }
                cur.Append(c);
            }
            if (cur.Length > 0) words.Add(cur.ToString());
            return words;
        }

        public static string ApplyKeywordCase(string keyword, KeywordCase mode, string typedPrefix)
        {
            switch (mode)
            {
                case KeywordCase.Lower:
                    return keyword.ToLowerInvariant();
                case KeywordCase.AsTyped:
                    var p = Matcher.NormalizePattern(typedPrefix);
                    if (p.Length > 0 && p == p.ToLowerInvariant() && p != p.ToUpperInvariant())
                        return keyword.ToLowerInvariant();
                    return keyword.ToUpperInvariant();
                default:
                    return keyword.ToUpperInvariant();
            }
        }
    }
}
