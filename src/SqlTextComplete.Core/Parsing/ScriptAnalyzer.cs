using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SqlTextComplete.Core.Catalog;

namespace SqlTextComplete.Core.Parsing
{
    /// <summary>
    /// Análise heurística (tolerante a erros) de um script T-SQL: lotes, instruções, tabelas referenciadas,
    /// aliases, CTEs, variáveis e tabelas temporárias.
    /// </summary>
    public static class ScriptAnalyzer
    {
        private static readonly Regex GoLine = new Regex(@"^\s*GO(\s+\d+)?\s*;?\s*(--.*)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly HashSet<string> ColumnDefinitionStopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CONSTRAINT", "PRIMARY", "UNIQUE", "CHECK", "FOREIGN", "INDEX", "PERIOD"
        };

        #region Lotes

        /// <summary>Limites [início, fim) do lote (separado por GO) que contém a posição.</summary>
        public static void GetBatchBounds(string text, int position, out int start, out int end)
        {
            start = 0;
            end = text.Length;
            if (text.Length == 0)
                return;

            position = Math.Max(0, Math.Min(position, text.Length));
            int s = 0, e = text.Length;
            ScanGoLines(text, text.Length, (ls, le) =>
            {
                if (position >= ls && position <= le)
                    return true; // linha do cursor nunca é separador
                if (le < position)
                {
                    s = Math.Min(le + 1, text.Length);
                    return true;
                }
                e = ls;
                return false;
            });
            start = s;
            end = e;
        }

        /// <summary>Início do lote que contém a posição (só varre até a posição).</summary>
        public static int FindBatchStart(string text, int position)
        {
            position = Math.Max(0, Math.Min(position, text?.Length ?? 0));
            if (position == 0)
                return 0;
            int start = 0;
            ScanGoLines(text, position, (ls, le) =>
            {
                if (le < position)
                    start = Math.Min(le + 1, text.Length);
                return true;
            });
            return start;
        }

        /// <summary>
        /// Varre o texto (até <paramref name="limit"/>) e chama <paramref name="onGo"/>(inícioDaLinha, fimDoConteúdo) para cada
        /// linha "GO" que esteja FORA de comentários de bloco e strings. Só varre caracteres; não aloca tokens.
        /// </summary>
        private static void ScanGoLines(string text, int limit, Func<int, int, bool> onGo)
        {
            int n = Math.Min(limit, text.Length);
            int i = 0;
            int blockDepth = 0;
            bool inString = false;
            bool atLineStart = true;

            while (i < n)
            {
                char c = text[i];

                if (blockDepth > 0)
                {
                    if (c == '/' && i + 1 < text.Length && text[i + 1] == '*') { blockDepth++; i += 2; continue; }
                    if (c == '*' && i + 1 < text.Length && text[i + 1] == '/') { blockDepth--; i += 2; continue; }
                    if (c == '\n') atLineStart = true;
                    i++;
                    continue;
                }

                if (inString)
                {
                    if (c == '\'')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '\'') { i += 2; continue; }
                        inString = false;
                    }
                    i++;
                    continue;
                }

                if (atLineStart)
                {
                    atLineStart = false;
                    int nl = text.IndexOf('\n', i);
                    int contentEnd = nl < 0 ? text.Length : nl;
                    int k = i;
                    while (k < contentEnd && (text[k] == ' ' || text[k] == '\t')) k++;
                    if (contentEnd - i <= 200 && k < contentEnd && (text[k] == 'G' || text[k] == 'g') &&
                        GoLine.IsMatch(text.Substring(i, contentEnd - i).TrimEnd('\r')))
                    {
                        if (!onGo(i, contentEnd))
                            return;
                        i = contentEnd; // o '\n' é tratado na próxima volta
                        continue;
                    }
                }

                switch (c)
                {
                    case '\n':
                        atLineStart = true;
                        i++;
                        break;
                    case '-' when i + 1 < text.Length && text[i + 1] == '-':
                    {
                        int nl = text.IndexOf('\n', i);
                        i = nl < 0 ? text.Length : nl;
                        break;
                    }
                    case '/' when i + 1 < text.Length && text[i + 1] == '*':
                        blockDepth = 1;
                        i += 2;
                        break;
                    case '\'':
                        inString = true;
                        i++;
                        break;
                    case '[':
                    case '"':
                    {
                        // identificador delimitado: termina no fechamento (com escape duplo) ou na quebra de linha
                        char close = c == '[' ? ']' : '"';
                        i++;
                        while (i < text.Length && text[i] != '\n')
                        {
                            if (text[i] == close)
                            {
                                if (i + 1 < text.Length && text[i + 1] == close) { i += 2; continue; }
                                i++;
                                break;
                            }
                            i++;
                        }
                        break;
                    }
                    default:
                        i++;
                        break;
                }
            }
        }

        /// <summary>
        /// Versão rápida (só o lote atual) da checagem de comentário/string, para uso na thread de UI.
        /// Com <paramref name="includeOpenBrackets"/>, também considera "dentro" um [identificador] (aberto ou fechado).
        /// </summary>
        public static bool IsInsideCommentOrStringFast(string text, int position, bool includeOpenBrackets = false)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            position = Math.Min(position, text.Length);
            int start = FindBatchStart(text, position);
            return SqlTokenizer.IsInsideCommentOrString(SqlTokenizer.Tokenize(text, start, position), position, includeOpenBrackets);
        }

        #endregion

        #region Análise principal

        public static BatchAnalysis Analyze(string text, int position)
        {
            text = text ?? string.Empty;
            GetBatchBounds(text, position, out int bStart, out int bEnd);

            var analysis = new BatchAnalysis
            {
                Text = text,
                BatchStart = bStart,
                BatchEnd = bEnd,
                Tokens = SqlTokenizer.Tokenize(text, bStart, bEnd).Where(t => t.Kind != SqlTokenKind.Comment).ToList(),
            };

            SplitStatements(analysis);
            foreach (var st in analysis.Statements)
            {
                ExtractCtes(analysis.Tokens, st);
                ExtractTableReferences(analysis.Tokens, st);
            }
            ExtractVariables(analysis);

            // Tabelas temporárias: documento inteiro (vivem na sessão, não no lote)
            var allTokens = (bStart == 0 && bEnd == text.Length)
                ? analysis.Tokens
                : SqlTokenizer.Tokenize(text).Where(t => t.Kind != SqlTokenKind.Comment).ToList();
            ExtractTempTables(allTokens, analysis.TempTables);

            return analysis;
        }

        /// <summary>Último "USE banco" antes da posição (no documento todo); null se não houver.</summary>
        public static string FindUseDatabase(string text, int position)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            var tokens = SqlTokenizer.Tokenize(text, 0, Math.Min(position, text.Length))
                .Where(t => t.Kind != SqlTokenKind.Comment).ToList();
            string db = null;
            int depth = 0;
            for (int i = 0; i < tokens.Count - 1; i++)
            {
                var t = tokens[i];
                if (t.Kind == SqlTokenKind.OpenParen) { depth++; continue; }
                if (t.Kind == SqlTokenKind.CloseParen) { depth = Math.Max(0, depth - 1); continue; }
                if (t.Kind == SqlTokenKind.Semicolon) { depth = 0; continue; }

                // USE só troca de banco como instrução: fora de parênteses (OPTION (USE HINT/PLAN ...)) e
                // nunca seguido de HINT/PLAN
                if (depth != 0 || !t.Is("USE"))
                    continue;
                var next = tokens[i + 1];
                if (!next.IsNameLike || next.Unterminated || next.End >= position)
                    continue; // nome ainda sendo digitado
                if (next.Kind == SqlTokenKind.Identifier && next.IsAny("HINT", "PLAN"))
                    continue;
                var prev = i > 0 ? tokens[i - 1] : null;
                if (prev != null && (prev.Kind == SqlTokenKind.OpenParen || prev.Kind == SqlTokenKind.Comma || prev.Is("OPTION")))
                    continue;
                db = next.Value;
            }
            return db;
        }

        #endregion

        #region Instruções

        private static void SplitStatements(BatchAnalysis a)
        {
            var toks = a.Tokens;
            SqlStatement cur = null;
            int depth = 0;
            int caseDepth = 0;

            for (int i = 0; i < toks.Count; i++)
            {
                var t = toks[i];

                if (t.Kind == SqlTokenKind.Semicolon && depth == 0)
                {
                    if (cur != null)
                    {
                        cur.EndIndex = i + 1;
                        a.Statements.Add(cur);
                        cur = null;
                    }
                    caseDepth = 0;
                    continue;
                }

                bool starts = false;
                if (depth == 0 && t.Kind == SqlTokenKind.Identifier)
                    starts = cur == null || IsStatementStart(toks, i, cur, caseDepth);

                if (starts && cur != null)
                {
                    cur.EndIndex = i;
                    a.Statements.Add(cur);
                    cur = null;
                    caseDepth = 0;
                }

                if (cur == null)
                {
                    cur = new SqlStatement
                    {
                        StartIndex = i,
                        FirstKeyword = t.Kind == SqlTokenKind.Identifier ? t.Text.ToUpperInvariant() : string.Empty,
                    };
                }

                if (t.Kind == SqlTokenKind.OpenParen) depth++;
                else if (t.Kind == SqlTokenKind.CloseParen) depth = Math.Max(0, depth - 1);
                else if (t.Is("CASE")) caseDepth++;
                else if (t.Is("END") && caseDepth > 0) caseDepth--;

                if (depth == 0 && t.Kind == SqlTokenKind.Identifier)
                {
                    if (t.Is("SELECT")) cur.HasSelect = true;
                    else if (t.Is("VALUES")) cur.HasValues = true;
                    if (cur.FirstKeyword == "WITH" && i != cur.StartIndex &&
                        t.IsAny("SELECT", "INSERT", "UPDATE", "DELETE", "MERGE"))
                        cur.MainQuerySeen = true;
                }
            }

            if (cur != null)
            {
                cur.EndIndex = toks.Count;
                a.Statements.Add(cur);
            }
        }

        private static bool IsStatementStart(List<SqlToken> toks, int i, SqlStatement cur, int caseDepth)
        {
            var t = toks[i];
            var prev = i > 0 ? toks[i - 1] : null;
            string first = cur.FirstKeyword;
            string kw = t.Text.ToUpperInvariant();

            switch (kw)
            {
                case "SELECT":
                    if (prev == null) return true;
                    if (prev.IsAny("UNION", "ALL", "EXCEPT", "INTERSECT", "AS", "FOR") || prev.Kind == SqlTokenKind.OpenParen)
                        return false;
                    if (first == "INSERT" && !cur.HasSelect && !cur.HasValues) return false;
                    if (first == "WITH" && !cur.MainQuerySeen) return false;
                    return true;

                case "INSERT":
                case "UPDATE":
                case "DELETE":
                case "MERGE":
                    if (prev != null && (prev.Kind == SqlTokenKind.Comma ||
                        prev.IsAny("THEN", "ON", "FOR", "AFTER", "OF", "INSTEAD", "GRANT", "DENY", "REVOKE", "NOT")))
                        return false;
                    if (first == "WITH" && !cur.MainQuerySeen) return false;
                    return true;

                case "WITH":
                {
                    if (first == "CREATE" || first == "ALTER") return false;
                    var next = i + 1 < toks.Count ? toks[i + 1] : null;
                    var next2 = i + 2 < toks.Count ? toks[i + 2] : null;
                    return next != null && next.IsNameLike && next2 != null &&
                           (next2.Is("AS") || next2.Kind == SqlTokenKind.OpenParen);
                }

                case "SET":
                    if (first == "UPDATE" || first == "MERGE" || first == "ALTER" || first == "CREATE") return false;
                    if (prev != null && prev.IsAny("DELETE", "UPDATE", "ON")) return false;
                    return true;

                case "END":
                case "ELSE":
                    return caseDepth == 0;

                case "BEGIN":
                    return true;

                case "DROP":
                case "ALTER":
                case "CREATE":
                    if (prev != null && prev.Is("OR")) return false;
                    if (first == "ALTER" && (kw == "DROP" || kw == "ALTER")) return false;
                    return true;

                case "EXEC":
                case "EXECUTE":
                    if (first == "INSERT" && !cur.HasSelect && !cur.HasValues) return false;
                    if (prev != null && (prev.Kind == SqlTokenKind.Comma || prev.IsAny("WITH", "GRANT", "DENY", "REVOKE"))) return false;
                    return true;

                case "IF":
                    if (prev != null && prev.IsAny("TABLE", "VIEW", "PROCEDURE", "PROC", "FUNCTION", "INDEX", "TRIGGER",
                            "SCHEMA", "DATABASE", "TYPE", "SEQUENCE", "SYNONYM", "USER", "ROLE", "COLUMN", "CONSTRAINT"))
                        return false;
                    return true;

                case "FETCH":
                    if (prev != null && prev.IsAny("ROWS", "ROW")) return false;
                    return true;

                case "GRANT":
                    if (prev != null && prev.Is("WITH")) return false;
                    return true;

                case "WHILE":
                case "DECLARE":
                case "PRINT":
                case "RETURN":
                case "USE":
                case "TRUNCATE":
                case "RAISERROR":
                case "THROW":
                case "GOTO":
                case "BREAK":
                case "CONTINUE":
                case "WAITFOR":
                case "OPEN":
                case "CLOSE":
                case "DEALLOCATE":
                case "COMMIT":
                case "ROLLBACK":
                case "SAVE":
                case "REVOKE":
                case "DENY":
                case "BACKUP":
                case "RESTORE":
                case "DBCC":
                    return true;

                default:
                    return false;
            }
        }

        #endregion

        #region Referências de tabela

        private static void ExtractTableReferences(List<SqlToken> toks, SqlStatement st)
        {
            int end = st.EndIndex;
            for (int i = st.StartIndex; i < end; i++)
            {
                var t = toks[i];
                if (t.Kind != SqlTokenKind.Identifier)
                    continue;
                var prev = i > 0 ? toks[i - 1] : null;
                var next = i + 1 < end ? toks[i + 1] : null;

                if (t.IsAny("FROM", "JOIN", "APPLY", "USING"))
                {
                    // DELETE FROM x / UPDATE ... FROM x: normal
                    ParseTableSources(toks, i + 1, end, st, t.Text.ToUpperInvariant(), allowComma: t.Is("FROM"), isTarget: false);
                }
                else if (t.Is("INTO"))
                {
                    bool afterInsert = prev != null && prev.Is("INSERT");
                    bool afterMerge = prev != null && prev.Is("MERGE");
                    ParseTableSources(toks, i + 1, end, st, "INTO", allowComma: false, isTarget: !afterMerge || afterInsert);
                }
                else if (t.Is("INSERT") && next != null && (next.IsNameLike || next.Kind == SqlTokenKind.Variable) && !next.Is("INTO"))
                {
                    if (!next.Is("TOP"))
                        ParseTableSources(toks, i + 1, end, st, "INSERT", allowComma: false, isTarget: true);
                }
                else if (t.Is("UPDATE") && next != null && (next.IsNameLike || next.Kind == SqlTokenKind.Variable) &&
                         !next.IsAny("STATISTICS", "SET") && (prev == null || !prev.IsAny("THEN", "ON", "FOR", "AFTER", "OF", "INSTEAD", "GRANT", "DENY", "REVOKE")))
                {
                    int j = i + 1;
                    if (toks[j].Is("TOP") && j + 1 < end && toks[j + 1].Kind == SqlTokenKind.OpenParen)
                        { int c = MatchParen(toks, j + 1, end); j = c < 0 ? end : c + 1; }
                    ParseTableSources(toks, j, end, st, "UPDATE", allowComma: false, isTarget: false);
                }
                else if (t.Is("MERGE"))
                {
                    int j = i + 1;
                    if (j < end && toks[j].Is("TOP") && j + 1 < end && toks[j + 1].Kind == SqlTokenKind.OpenParen)
                        { int c = MatchParen(toks, j + 1, end); j = c < 0 ? end : c + 1; }
                    if (j < end && toks[j].Is("INTO")) continue; // tratado pelo INTO
                    ParseTableSources(toks, j, end, st, "MERGE", allowComma: false, isTarget: false);
                }
                else if (t.Is("TABLE") && prev != null && prev.IsAny("TRUNCATE", "DROP", "ALTER"))
                {
                    int j = i + 1;
                    if (j + 1 < end && toks[j].Is("IF") && toks[j + 1].Is("EXISTS")) j += 2;
                    ParseTableSources(toks, j, end, st, "TABLE", allowComma: true, isTarget: true);
                }
                else if (t.Is("DELETE") && next != null && next.IsNameLike && !next.IsAny("FROM", "TOP"))
                {
                    ParseTableSources(toks, i + 1, end, st, "DELETE", allowComma: false, isTarget: false);
                }
            }

            // "UPDATE a SET ... FROM Tabela a": a primeira referência é só o alias -> remove
            var aliases = new HashSet<string>(st.Tables.Where(r => r.Alias != null).Select(r => r.Alias), StringComparer.OrdinalIgnoreCase);
            st.Tables.RemoveAll(r => r.Alias == null && r.NameParts.Count == 1 &&
                                     (r.IntroducedBy == "UPDATE" || r.IntroducedBy == "DELETE") &&
                                     aliases.Contains(r.ObjectName));

            // Marca CTEs
            foreach (var r in st.Tables)
            {
                if (r.Kind == TableRefKind.Object && r.NameParts.Count == 1)
                {
                    var cte = st.Ctes.FirstOrDefault(c => string.Equals(c.Name, r.ObjectName, StringComparison.OrdinalIgnoreCase));
                    if (cte != null)
                    {
                        r.Kind = TableRefKind.Cte;
                        r.KnownColumns = cte.Columns;
                    }
                    else if (r.ObjectName.StartsWith("#", StringComparison.Ordinal))
                    {
                        r.Kind = TableRefKind.TempTable;
                    }
                }
            }
        }

        private static void ParseTableSources(List<SqlToken> toks, int j, int end, SqlStatement st, string introducedBy, bool allowComma, bool isTarget)
        {
            int guard = 0;
            while (j < end && guard++ < 200)
            {
                var tk = toks[j];
                TableReference r = null;

                if (tk.Kind == SqlTokenKind.OpenParen)
                {
                    int close = MatchParen(toks, j, end);
                    var cols = ExtractSelectColumns(toks, j + 1, close < 0 ? end : close);
                    r = new TableReference { Kind = TableRefKind.Derived, TokenIndex = j, Position = tk.Start, KnownColumns = cols };
                    j = close < 0 ? end : close + 1;
                }
                else if (tk.Kind == SqlTokenKind.Variable && !tk.Text.StartsWith("@@", StringComparison.Ordinal))
                {
                    r = new TableReference { Kind = TableRefKind.TableVariable, TokenIndex = j, Position = tk.Start };
                    r.NameParts.Add(tk.Text);
                    j++;
                }
                else if (tk.IsNameLike && !(tk.Kind == SqlTokenKind.Identifier && SqlKeywords.NotAlias.Contains(tk.Text)))
                {
                    r = new TableReference { Kind = TableRefKind.Object, TokenIndex = j, Position = tk.Start };
                    r.NameParts = ReadMultipartName(toks, ref j, end);
                    if (j < end && toks[j].Kind == SqlTokenKind.OpenParen)
                    {
                        int close = MatchParen(toks, j, end);
                        j = close < 0 ? end : close + 1;
                        r.IsFunctionCall = true;
                    }
                }
                else
                {
                    return;
                }

                r.IntroducedBy = introducedBy;
                r.IsInsertTarget = isTarget;
                ReadAlias(toks, ref j, end, r);

                // AS x (c1, c2)
                if (j < end && toks[j].Kind == SqlTokenKind.OpenParen && r.Alias != null && r.Kind == TableRefKind.Derived)
                {
                    int close = MatchParen(toks, j, end);
                    r.KnownColumns = ReadIdentifierList(toks, j + 1, close < 0 ? end : close);
                    j = close < 0 ? end : close + 1;
                }

                // Dicas de tabela: WITH (NOLOCK)
                if (j + 1 < end && toks[j].Is("WITH") && toks[j + 1].Kind == SqlTokenKind.OpenParen)
                {
                    int close = MatchParen(toks, j + 1, end);
                    j = close < 0 ? end : close + 1;
                }

                if (r.Kind != TableRefKind.Derived || r.Alias != null)
                {
                    if (r.NameParts.Count == 0 || !string.IsNullOrEmpty(r.ObjectName) || r.Kind == TableRefKind.Derived)
                        st.Tables.Add(r);
                }

                if (allowComma && j < end && toks[j].Kind == SqlTokenKind.Comma)
                {
                    j++;
                    continue;
                }
                return;
            }
        }

        private static List<string> ReadMultipartName(List<SqlToken> toks, ref int j, int end)
        {
            var parts = new List<string> { toks[j].Value };
            j++;
            while (j < end && toks[j].Kind == SqlTokenKind.Dot)
            {
                j++;
                if (j < end && toks[j].IsNameLike)
                {
                    parts.Add(toks[j].Value);
                    j++;
                }
                else if (j < end && toks[j].Kind == SqlTokenKind.Dot)
                {
                    parts.Add(string.Empty); // db..tabela
                }
                else
                {
                    parts.Add(string.Empty); // ponto final (digitando)
                    break;
                }
            }
            return parts;
        }

        private static void ReadAlias(List<SqlToken> toks, ref int j, int end, TableReference r)
        {
            if (j >= end)
                return;
            if (toks[j].Is("AS"))
            {
                if (j + 1 < end && toks[j + 1].IsNameLike)
                {
                    r.Alias = toks[j + 1].Value;
                    r.AliasPosition = toks[j + 1].Start;
                    j += 2;
                }
                else
                {
                    j++;
                }
                return;
            }
            var t = toks[j];
            if (t.Kind == SqlTokenKind.QuotedIdentifier ||
                (t.Kind == SqlTokenKind.Identifier && !SqlKeywords.NotAlias.Contains(t.Text) && !t.Text.StartsWith("#", StringComparison.Ordinal)))
            {
                // Um identificador seguido de '.' é o início da próxima coisa, não alias
                if (j + 1 < end && toks[j + 1].Kind == SqlTokenKind.Dot)
                    return;
                r.Alias = t.Value;
                r.AliasPosition = t.Start;
                j++;
            }
        }

        internal static int MatchParen(List<SqlToken> toks, int openIndex, int end)
        {
            int depth = 0;
            for (int k = openIndex; k < end; k++)
            {
                if (toks[k].Kind == SqlTokenKind.OpenParen) depth++;
                else if (toks[k].Kind == SqlTokenKind.CloseParen)
                {
                    depth--;
                    if (depth == 0) return k;
                }
            }
            return -1;
        }

        private static List<string> ReadIdentifierList(List<SqlToken> toks, int from, int to)
        {
            var list = new List<string>();
            for (int k = from; k < to; k++)
                if (toks[k].IsNameLike && (k == from || toks[k - 1].Kind == SqlTokenKind.Comma))
                    list.Add(toks[k].Value);
            return list;
        }

        /// <summary>Extrai nomes de colunas da lista do SELECT no intervalo [from, to).</summary>
        internal static List<string> ExtractSelectColumns(List<SqlToken> toks, int from, int to)
        {
            var result = new List<string>();
            int k = from;
            // pula WITH ... de CTE aninhada é raro; procura o primeiro SELECT no nível 0
            int depth = 0;
            for (; k < to; k++)
            {
                if (toks[k].Kind == SqlTokenKind.OpenParen) depth++;
                else if (toks[k].Kind == SqlTokenKind.CloseParen) depth--;
                else if (depth == 0 && toks[k].Is("SELECT")) break;
            }
            if (k >= to)
                return result;
            k++;

            // DISTINCT / ALL / TOP n
            while (k < to && toks[k].IsAny("DISTINCT", "ALL")) k++;
            if (k < to && toks[k].Is("TOP"))
            {
                k++;
                if (k < to && toks[k].Kind == SqlTokenKind.OpenParen)
                {
                    int c = MatchParen(toks, k, to);
                    k = c < 0 ? to : c + 1;
                }
                else k++;
                while (k < to && toks[k].IsAny("PERCENT", "WITH", "TIES")) k++;
            }

            var item = new List<SqlToken>();
            depth = 0;
            for (; k <= to; k++)
            {
                bool atEnd = k == to;
                var t = atEnd ? null : toks[k];
                bool stop = atEnd || (depth == 0 && t.Kind == SqlTokenKind.Identifier &&
                                      t.IsAny("FROM", "INTO", "WHERE", "GROUP", "ORDER", "HAVING", "UNION", "EXCEPT", "INTERSECT", "OPTION", "FOR"));
                if (stop || (depth == 0 && t.Kind == SqlTokenKind.Comma))
                {
                    var name = SelectItemName(item);
                    if (!string.IsNullOrEmpty(name)) result.Add(name);
                    item.Clear();
                    if (stop) break;
                    continue;
                }
                if (t.Kind == SqlTokenKind.OpenParen) depth++;
                else if (t.Kind == SqlTokenKind.CloseParen) depth--;
                item.Add(t);
            }
            return result;
        }

        private static string SelectItemName(List<SqlToken> item)
        {
            if (item.Count == 0)
                return null;
            // alias = expr
            if (item.Count >= 2 && item[0].IsNameLike && item[1].Kind == SqlTokenKind.Operator && item[1].Text == "=")
                return item[0].Value;
            var last = item[item.Count - 1];
            if (!last.IsNameLike && !(last.Kind == SqlTokenKind.String && item.Count >= 2 && item[item.Count - 2].Is("AS")))
                return null;
            if (last.Kind == SqlTokenKind.String)
                return last.Text.Trim('\'', 'N');
            if (item.Count == 1)
                return last.Value;
            var before = item[item.Count - 2];
            if (before.Is("AS") || before.Kind == SqlTokenKind.Dot)
                return last.Value;
            if (before.IsNameLike || before.Kind == SqlTokenKind.CloseParen || before.Kind == SqlTokenKind.Number ||
                before.Kind == SqlTokenKind.String || before.Kind == SqlTokenKind.Variable)
                return last.Value; // alias implícito
            return null;
        }

        #endregion

        #region CTEs, variáveis, temporárias

        private static void ExtractCtes(List<SqlToken> toks, SqlStatement st)
        {
            if (st.FirstKeyword != "WITH")
                return;
            int j = st.StartIndex + 1;
            int end = st.EndIndex;
            int guard = 0;
            while (j < end && guard++ < 100)
            {
                if (!toks[j].IsNameLike) return;
                var cte = new CteDefinition { Name = toks[j].Value, Position = toks[j].Start };
                j++;
                List<string> explicitCols = null;
                if (j < end && toks[j].Kind == SqlTokenKind.OpenParen)
                {
                    int close = MatchParen(toks, j, end);
                    explicitCols = ReadIdentifierList(toks, j + 1, close < 0 ? end : close);
                    j = close < 0 ? end : close + 1;
                }
                if (j < end && toks[j].Is("AS")) j++;
                if (j < end && toks[j].Kind == SqlTokenKind.OpenParen)
                {
                    int close = MatchParen(toks, j, end);
                    cte.Columns = explicitCols ?? ExtractSelectColumns(toks, j + 1, close < 0 ? end : close);
                    st.Ctes.Add(cte);
                    j = close < 0 ? end : close + 1;
                }
                else
                {
                    if (explicitCols != null) cte.Columns = explicitCols;
                    st.Ctes.Add(cte);
                    return;
                }
                if (j < end && toks[j].Kind == SqlTokenKind.Comma) { j++; continue; }
                return;
            }
        }

        private static void ExtractVariables(BatchAnalysis a)
        {
            var toks = a.Tokens;
            for (int i = 0; i < toks.Count; i++)
            {
                var t = toks[i];
                if (t.Kind != SqlTokenKind.Variable || t.Text.StartsWith("@@", StringComparison.Ordinal) || t.Text.Length < 2)
                    continue;

                a.Variables.TryGetValue(t.Text, out var existing);
                if (existing != null && existing.DataType != null)
                    continue;

                string type = null;
                int j = i + 1;
                if (j < toks.Count && toks[j].Is("AS")) j++;
                if (j < toks.Count && toks[j].IsNameLike &&
                    (!SqlKeywords.NotAlias.Contains(toks[j].Text) || toks[j].IsAny("TABLE", "CURSOR")))
                {
                    var typeTok = toks[j];
                    type = typeTok.Text;
                    int k = j + 1;
                    // schema.tipo
                    if (k + 1 < toks.Count && toks[k].Kind == SqlTokenKind.Dot && toks[k + 1].IsNameLike)
                    {
                        type += "." + toks[k + 1].Text;
                        k += 2;
                    }
                    if (k < toks.Count && toks[k].Kind == SqlTokenKind.OpenParen)
                    {
                        int close = MatchParen(toks, k, toks.Count);
                        if (typeTok.Is("TABLE"))
                        {
                            var lt = new LocalTableDefinition { Name = t.Text, Position = t.Start };
                            lt.Columns = ParseColumnDefinitions(toks, k, close < 0 ? toks.Count : close);
                            a.TableVariables[t.Text] = lt;
                            type = "TABLE";
                        }
                        else if (close > k)
                        {
                            type += "(" + string.Join("", toks.Skip(k + 1).Take(close - k - 1).Select(x => x.Text)) + ")";
                        }
                    }
                }

                a.Variables[t.Text] = new VariableDeclaration { Name = t.Text, DataType = type, Position = t.Start };
            }
        }

        private static void ExtractTempTables(List<SqlToken> toks, Dictionary<string, LocalTableDefinition> target)
        {
            for (int i = 0; i < toks.Count; i++)
            {
                var t = toks[i];
                // CREATE TABLE #x ( ... )
                if (t.Is("TABLE") && i > 0 && toks[i - 1].Is("CREATE") && i + 1 < toks.Count &&
                    toks[i + 1].IsNameLike && toks[i + 1].Value.StartsWith("#", StringComparison.Ordinal))
                {
                    var name = toks[i + 1].Value;
                    if (i + 2 < toks.Count && toks[i + 2].Kind == SqlTokenKind.OpenParen)
                    {
                        int close = MatchParen(toks, i + 2, toks.Count);
                        target[name] = new LocalTableDefinition
                        {
                            Name = name,
                            Position = toks[i + 1].Start,
                            Columns = ParseColumnDefinitions(toks, i + 2, close < 0 ? toks.Count : close),
                        };
                    }
                }
                // SELECT ... INTO #x FROM
                else if (t.Is("INTO") && i + 1 < toks.Count && toks[i + 1].IsNameLike &&
                         toks[i + 1].Value.StartsWith("#", StringComparison.Ordinal) && (i == 0 || !toks[i - 1].Is("INSERT")))
                {
                    var name = toks[i + 1].Value;
                    // procura o SELECT correspondente (mesmo nível)
                    int depth = 0;
                    int k = i - 1;
                    for (; k >= 0; k--)
                    {
                        if (toks[k].Kind == SqlTokenKind.CloseParen) depth++;
                        else if (toks[k].Kind == SqlTokenKind.OpenParen) { if (depth == 0) break; depth--; }
                        else if (depth == 0 && toks[k].Is("SELECT")) break;
                    }
                    if (k >= 0 && toks[k].Is("SELECT"))
                    {
                        var cols = ExtractSelectColumns(toks, k, i);
                        if (!target.TryGetValue(name, out var existing) || existing.Columns.Count == 0)
                            target[name] = new LocalTableDefinition { Name = name, Position = toks[i + 1].Start, Columns = cols };
                    }
                }
            }
        }

        private static List<string> ParseColumnDefinitions(List<SqlToken> toks, int open, int close)
        {
            var cols = new List<string>();
            int depth = 0;
            bool expectName = true;
            for (int k = open + 1; k < close; k++)
            {
                var t = toks[k];
                if (t.Kind == SqlTokenKind.OpenParen) { depth++; continue; }
                if (t.Kind == SqlTokenKind.CloseParen) { depth--; continue; }
                if (depth > 0) continue;
                if (t.Kind == SqlTokenKind.Comma) { expectName = true; continue; }
                if (expectName)
                {
                    if (t.IsNameLike && !ColumnDefinitionStopWords.Contains(t.Text))
                        cols.Add(t.Value);
                    expectName = false;
                }
            }
            return cols;
        }

        #endregion
    }
}
