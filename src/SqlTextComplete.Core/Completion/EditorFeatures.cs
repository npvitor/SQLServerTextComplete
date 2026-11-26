using System;
using System.Collections.Generic;
using System.Linq;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Core.Parsing;

namespace SqlTextComplete.Core.Completion
{
    /// <summary>Uma substituição de texto [Start, Start+Length) -> Text.</summary>
    public sealed class TextEdit
    {
        public TextEdit(int start, int length, string text)
        {
            Start = start;
            Length = length;
            Text = text;
        }

        public int Start { get; }
        public int Length { get; }
        public string Text { get; }
    }

    /// <summary>Recursos de edição que não são a lista de completação.</summary>
    public static class EditorFeatures
    {
        /// <summary>
        /// "SELECT *" + Tab => lista de colunas. Funciona com "*" e "alias.*".
        /// Retorna null se não houver o que expandir.
        /// </summary>
        public static TextEdit TryExpandStar(string text, int caret, IMetadataProvider md)
        {
            if (string.IsNullOrEmpty(text) || caret <= 0 || caret > text.Length || text[caret - 1] != '*')
                return null;
            if (ScriptAnalyzer.IsInsideCommentOrStringFast(text, caret))
                return null;

            md = md ?? EmptyMetadataProvider.Instance;
            var ba = ScriptAnalyzer.Analyze(text, caret);
            var toks = ba.Tokens;
            int idx = ba.LastTokenIndexBefore(caret);
            if (idx < 1 || toks[idx].Text != "*" || toks[idx].End != caret)
                return null;

            var stmt = ba.StatementContaining(idx);
            if (stmt == null)
                return null;

            var prev = toks[idx - 1];
            List<TableReference> scope;
            int start;
            bool qualify;

            if (prev.Kind == SqlTokenKind.Dot && idx >= 2 && toks[idx - 2].IsNameLike)
            {
                var name = toks[idx - 2].Value;
                var r = stmt.Tables.FirstOrDefault(x => string.Equals(x.ExposedName, name, StringComparison.OrdinalIgnoreCase));
                if (r == null) return null;
                scope = new List<TableReference> { r };
                start = toks[idx - 2].Start;
                qualify = true;
            }
            else if (prev.Is("SELECT") || prev.Is("DISTINCT") || prev.Kind == SqlTokenKind.Comma ||
                     (prev.Kind == SqlTokenKind.Number && idx >= 2 && toks[idx - 2].Is("TOP")) ||
                     (prev.Kind == SqlTokenKind.CloseParen && IsTopParen(toks, idx - 1)))
            {
                scope = stmt.Tables.Where(r => !r.IsInsertTarget).ToList();
                start = toks[idx].Start;
                qualify = scope.Count > 1;
            }
            else
            {
                return null;
            }

            if (scope.Count == 0)
                return null;

            var list = CompletionEngine.BuildColumnList(scope, ba, md, qualify, "\u0001");
            if (string.IsNullOrEmpty(list))
                return null;

            var cols = list.Split('\u0001');
            string joined;
            if (cols.Length > 4)
            {
                // uma coluna por linha, alinhada à posição do '*'
                int lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
                var indent = new string(text.Substring(lineStart, start - lineStart).Select(c => c == '\t' ? '\t' : ' ').ToArray());
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                joined = string.Join("," + nl + indent, cols);
            }
            else
            {
                joined = string.Join(", ", cols);
            }

            return new TextEdit(start, caret - start, joined);
        }

        private static bool IsTopParen(List<SqlToken> toks, int closeIdx)
        {
            int depth = 0;
            for (int k = closeIdx; k >= 0; k--)
            {
                if (toks[k].Kind == SqlTokenKind.CloseParen) depth++;
                else if (toks[k].Kind == SqlTokenKind.OpenParen && --depth == 0)
                    return k > 0 && toks[k - 1].Is("TOP");
            }
            return false;
        }

        /// <summary>
        /// Ajusta a caixa da palavra-chave que termina em <paramref name="wordEnd"/> (chamado ao digitar espaço, Enter, '(' etc.).
        /// Funções internas (COUNT, GETDATE...) só quando <paramref name="followedByParen"/>.
        /// </summary>
        public static TextEdit TryFixKeywordCase(string text, int wordEnd, KeywordCase mode, bool followedByParen)
        {
            if (mode == KeywordCase.AsTyped || string.IsNullOrEmpty(text) || wordEnd <= 0 || wordEnd > text.Length)
                return null;

            int s = wordEnd;
            while (s > 0 && SqlTokenizer.IsIdentifierPart(text[s - 1])) s--;
            if (s == wordEnd) return null;
            char first = text[s];
            if (!char.IsLetter(first)) return null;               // @var, #temp, números
            if (s > 0 && (text[s - 1] == '.' || text[s - 1] == '[' || text[s - 1] == '"')) return null; // a.Key, [Key]

            var word = text.Substring(s, wordEnd - s);
            bool isKeyword = SqlKeywords.IsCaseInsensitiveKeyword(word) ||
                             (followedByParen && SqlKeywords.FindFunction(word) != null);
            if (!isKeyword) return null;

            var wanted = mode == KeywordCase.Lower ? word.ToLowerInvariant() : word.ToUpperInvariant();
            if (wanted == word) return null;

            // protege comentários, strings e [nomes com espaço] (abertos ou fechados)
            if (ScriptAnalyzer.IsInsideCommentOrStringFast(text, s, includeOpenBrackets: true))
                return null;

            // alias logo após AS (ex.: "AS key") não deve mudar — pouco comum, mas seguro
            int p = s - 1;
            while (p >= 0 && (text[p] == ' ' || text[p] == '\t')) p--;
            if (p >= 1 && (text[p] == 's' || text[p] == 'S') && (text[p - 1] == 'a' || text[p - 1] == 'A') &&
                (p - 2 < 0 || !SqlTokenizer.IsIdentifierPart(text[p - 2])) && !followedByParen)
            {
                // "AS <palavra>": mantém se não for uma palavra que normalmente segue AS
                if (!word.Equals("SELECT", StringComparison.OrdinalIgnoreCase) && !word.Equals("BEGIN", StringComparison.OrdinalIgnoreCase) &&
                    !word.Equals("RETURN", StringComparison.OrdinalIgnoreCase))
                    return null;
            }

            return new TextEdit(s, word.Length, wanted);
        }
    }
}
