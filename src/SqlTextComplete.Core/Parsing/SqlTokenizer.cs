using System;
using System.Collections.Generic;

namespace SqlTextComplete.Core.Parsing
{
    /// <summary>
    /// Tokenizador T-SQL tolerante a texto incompleto (o usuário está digitando).
    /// Nunca lança exceção: qualquer coisa desconhecida vira Operator.
    /// </summary>
    public static class SqlTokenizer
    {
        public static bool IsIdentifierStart(char c) =>
            char.IsLetter(c) || c == '_' || c == '#' || c == '@' || c == '$';

        public static bool IsIdentifierPart(char c) =>
            char.IsLetterOrDigit(c) || c == '_' || c == '#' || c == '@' || c == '$';

        public static List<SqlToken> Tokenize(string text) => Tokenize(text, 0, text?.Length ?? 0);

        public static List<SqlToken> Tokenize(string text, int start, int end)
        {
            var tokens = new List<SqlToken>();
            if (string.IsNullOrEmpty(text))
                return tokens;
            if (end > text.Length) end = text.Length;
            int i = Math.Max(0, start);

            while (i < end)
            {
                char c = text[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                // Comentário de linha
                if (c == '-' && i + 1 < end && text[i + 1] == '-')
                {
                    int s = i;
                    while (i < end && text[i] != '\n' && text[i] != '\r') i++;
                    tokens.Add(new SqlToken(SqlTokenKind.Comment, s, text.Substring(s, i - s)));
                    continue;
                }

                // Comentário de bloco (T-SQL permite aninhamento)
                if (c == '/' && i + 1 < end && text[i + 1] == '*')
                {
                    int s = i;
                    int depth = 0;
                    bool closed = false;
                    while (i < end)
                    {
                        if (text[i] == '/' && i + 1 < end && text[i + 1] == '*') { depth++; i += 2; continue; }
                        if (text[i] == '*' && i + 1 < end && text[i + 1] == '/')
                        {
                            depth--; i += 2;
                            if (depth == 0) { closed = true; break; }
                            continue;
                        }
                        i++;
                    }
                    tokens.Add(new SqlToken(SqlTokenKind.Comment, s, text.Substring(s, i - s), !closed));
                    continue;
                }

                // Strings: 'abc' e N'abc'
                if (c == '\'' || ((c == 'N' || c == 'n') && i + 1 < end && text[i + 1] == '\''))
                {
                    int s = i;
                    i += c == '\'' ? 1 : 2;
                    bool closed = false;
                    while (i < end)
                    {
                        if (text[i] == '\'')
                        {
                            if (i + 1 < end && text[i + 1] == '\'') { i += 2; continue; }
                            i++; closed = true; break;
                        }
                        i++;
                    }
                    tokens.Add(new SqlToken(SqlTokenKind.String, s, text.Substring(s, i - s), !closed));
                    continue;
                }

                // [identificador]
                if (c == '[')
                {
                    int s = i++;
                    bool closed = false;
                    while (i < end)
                    {
                        if (text[i] == ']')
                        {
                            if (i + 1 < end && text[i + 1] == ']') { i += 2; continue; }
                            i++; closed = true; break;
                        }
                        if (text[i] == '\n' || text[i] == '\r') break; // não atravessa linhas enquanto aberto
                        i++;
                    }
                    tokens.Add(new SqlToken(SqlTokenKind.QuotedIdentifier, s, text.Substring(s, i - s), !closed));
                    continue;
                }

                // "identificador"
                if (c == '"')
                {
                    int s = i++;
                    bool closed = false;
                    while (i < end)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < end && text[i + 1] == '"') { i += 2; continue; }
                            i++; closed = true; break;
                        }
                        if (text[i] == '\n' || text[i] == '\r') break;
                        i++;
                    }
                    tokens.Add(new SqlToken(SqlTokenKind.QuotedIdentifier, s, text.Substring(s, i - s), !closed));
                    continue;
                }

                // Números (inclui .5, 1e10, 0x1F)
                if (char.IsDigit(c) || (c == '.' && i + 1 < end && char.IsDigit(text[i + 1])))
                {
                    int s = i;
                    if (c == '0' && i + 1 < end && (text[i + 1] == 'x' || text[i + 1] == 'X'))
                    {
                        i += 2;
                        while (i < end && Uri.IsHexDigit(text[i])) i++;
                    }
                    else
                    {
                        while (i < end && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                        if (i < end && (text[i] == 'e' || text[i] == 'E'))
                        {
                            int save = i;
                            i++;
                            if (i < end && (text[i] == '+' || text[i] == '-')) i++;
                            if (i < end && char.IsDigit(text[i]))
                                while (i < end && char.IsDigit(text[i])) i++;
                            else
                                i = save;
                        }
                    }
                    tokens.Add(new SqlToken(SqlTokenKind.Number, s, text.Substring(s, i - s)));
                    continue;
                }

                if (IsIdentifierStart(c))
                {
                    int s = i++;
                    while (i < end && IsIdentifierPart(text[i])) i++;
                    var kind = c == '@' ? SqlTokenKind.Variable : SqlTokenKind.Identifier;
                    tokens.Add(new SqlToken(kind, s, text.Substring(s, i - s)));
                    continue;
                }

                SqlTokenKind k;
                switch (c)
                {
                    case '.': k = SqlTokenKind.Dot; break;
                    case ',': k = SqlTokenKind.Comma; break;
                    case '(': k = SqlTokenKind.OpenParen; break;
                    case ')': k = SqlTokenKind.CloseParen; break;
                    case ';': k = SqlTokenKind.Semicolon; break;
                    default: k = SqlTokenKind.Operator; break;
                }

                if (k == SqlTokenKind.Operator && i + 1 < end)
                {
                    string two = text.Substring(i, 2);
                    if (two == "<=" || two == ">=" || two == "<>" || two == "!=" || two == "!<" || two == "!>" ||
                        two == "+=" || two == "-=" || two == "*=" || two == "/=" || two == "%=" || two == "&=" ||
                        two == "|=" || two == "^=" || two == "::")
                    {
                        tokens.Add(new SqlToken(k, i, two));
                        i += 2;
                        continue;
                    }
                }

                tokens.Add(new SqlToken(k, i, c.ToString()));
                i++;
            }

            return tokens;
        }

        /// <summary>
        /// Verdadeiro se a posição está dentro de um comentário, string ou identificador entre aspas duplas.
        /// (Identificador entre colchetes aberto NÃO conta: queremos completar "[Cust".)
        /// </summary>
        public static bool IsInsideCommentOrString(string text, int position) =>
            IsInsideCommentOrString(Tokenize(text, 0, Math.Min(position, text?.Length ?? 0)), position);

        public static bool IsInsideCommentOrString(IList<SqlToken> tokens, int position) =>
            IsInsideCommentOrString(tokens, position, includeBrackets: false);

        /// <param name="includeBrackets">Também considera "dentro" um [identificador] (aberto ou fechado).</param>
        public static bool IsInsideCommentOrString(IList<SqlToken> tokens, int position, bool includeBrackets)
        {
            for (int i = tokens.Count - 1; i >= 0; i--)
            {
                var t = tokens[i];
                if (t.End < position)
                    return false;
                if (t.Start >= position)
                    continue;

                // t.Start < position <= t.End
                if (t.Kind == SqlTokenKind.Comment)
                {
                    // comentário de linha: posição no fim ainda está dentro dele
                    if (t.Text.StartsWith("--", StringComparison.Ordinal)) return true;
                    return position < t.End || t.Unterminated;
                }
                if (t.Kind == SqlTokenKind.String)
                    return position < t.End || t.Unterminated;
                if (t.Kind == SqlTokenKind.QuotedIdentifier && (t.Text[0] == '"' || (includeBrackets && t.Text[0] == '[')))
                    return position < t.End || t.Unterminated;
                return false;
            }
            return false;
        }
    }
}
