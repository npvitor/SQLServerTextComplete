using System;
using System.Collections.Generic;
using System.Linq;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Core.Parsing;

namespace SqlTextComplete.Core.Completion
{
    /// <summary>
    /// Motor de completação contextual de T-SQL (independente do SSMS/Visual Studio).
    /// </summary>
    public sealed class CompletionEngine
    {
        // Prioridades (menor aparece antes, dentro da mesma qualidade de match)
        private const int PJoin = 0, PStar = 1, PColumn = 2, PAlias = 3, PLocalTable = 3, PTable = 4, PView = 5,
            PVariable = 4, PParam = 1, PTableFunc = 6, PProc = 4, PUserFunc = 6, PFunction = 7, PKeyword = 8,
            PSchema = 9, PDatabase = 10, PSystemObj = 11, PSnippet = 12, PSysVar = 9, PDataType = 3;

        private readonly CompletionOptions _options;

        // Versão de T-SQL do banco atual (null = desconhecida). Definida a cada GetCompletions: uma instância por pedido.
        private int? _version;

        public CompletionEngine(CompletionOptions options = null)
        {
            _options = options ?? new CompletionOptions();
        }

        public CompletionOptions Options => _options;

        #region Gatilho / commit

        private static readonly HashSet<string> SpaceTriggerWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FROM", "JOIN", "APPLY", "EXEC", "EXECUTE", "USE", "ON", "INTO", "UPDATE"
        };

        /// <summary>Decide se a digitação de <paramref name="typedChar"/> (já inserido antes de <paramref name="caret"/>) abre a lista.</summary>
        public static bool ShouldTrigger(string text, int caret, char typedChar)
        {
            if (string.IsNullOrEmpty(text) || caret <= 0 || caret > text.Length)
                return false;

            if (typedChar == '.')
            {
                if (caret < 2) return false;
                char b = text[caret - 2];
                if (!(SqlTokenizer.IsIdentifierPart(b) || b == ']' || b == '"' || b == '.')) return false;
                var q = IdentifierHelper.ReadQualifierBackward(text, caret - 1, out _);
                if (q.Count == 0) return false;
                return !ScriptAnalyzer.IsInsideCommentOrStringFast(text, caret);
            }

            if (typedChar == ' ')
            {
                int e = caret - 1;
                int s = e;
                while (s > 0 && SqlTokenizer.IsIdentifierPart(text[s - 1])) s--;
                if (s == e) return false;
                var word = text.Substring(s, e - s);
                if (!SpaceTriggerWords.Contains(word)) return false;
                if (word.Equals("INTO", StringComparison.OrdinalIgnoreCase))
                {
                    // só INSERT INTO / MERGE INTO
                    int p = s - 1;
                    while (p >= 0 && char.IsWhiteSpace(text[p])) p--;
                    int ps = p;
                    while (ps >= 0 && SqlTokenizer.IsIdentifierPart(text[ps])) ps--;
                    var pw = p >= 0 ? text.Substring(ps + 1, p - ps) : "";
                    if (!pw.Equals("INSERT", StringComparison.OrdinalIgnoreCase) && !pw.Equals("MERGE", StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                return !ScriptAnalyzer.IsInsideCommentOrStringFast(text, caret);
            }

            if (SqlTokenizer.IsIdentifierStart(typedChar) || typedChar == '[')
            {
                IdentifierHelper.FindWordSpan(text, caret, out int ws, out _);
                int len = caret - ws;
                if (len != 1)
                    return false; // só no começo da palavra
                if (ws > 0 && (char.IsDigit(text[ws - 1])))
                    return false;
                return !ScriptAnalyzer.IsInsideCommentOrStringFast(text, caret);
            }

            return false;
        }

        /// <summary>Se o caractere digitado deve confirmar o item selecionado.</summary>
        /// <summary>
        /// Texto a inserir quando o item é confirmado digitando <paramref name="ch"/> (o caractere é inserido depois):
        /// com "(", corta no primeiro parêntese ("GETDATE()" -> "GETDATE", "dbo.fn($|$)" -> "dbo.fn"), senão ficaria
        /// "GETDATE()(" ; com ".", tira o alias automático ("Customers c" -> "Customers"), senão ficaria "Customers c.".
        /// </summary>
        public static string InsertTextForCommitChar(SqlCompletionItem item, char ch)
        {
            string insert = item?.InsertText ?? item?.DisplayText ?? string.Empty;
            switch (ch)
            {
                case '(':
                {
                    int p = IndexOfTopLevel(insert, c => c == '(');
                    return p > 0 ? insert.Substring(0, p).TrimEnd() : insert;
                }
                case '.':
                    if (item != null && (item.Kind == SqlCompletionKind.Table || item.Kind == SqlCompletionKind.View ||
                                         item.Kind == SqlCompletionKind.Synonym || item.Kind == SqlCompletionKind.Cte ||
                                         item.Kind == SqlCompletionKind.TempTable))
                    {
                        int s = LastIndexOfTopLevel(insert, c => c == ' ');
                        return s > 0 ? insert.Substring(0, s) : insert;
                    }
                    return insert;
                default:
                    return insert;
            }
        }

        // posições fora de [colchetes] e "aspas"
        private static int IndexOfTopLevel(string s, Func<char, bool> pred)
        {
            char close = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (close != '\0') { if (c == close) close = '\0'; continue; }
                if (c == '[') { close = ']'; continue; }
                if (c == '"') { close = '"'; continue; }
                if (pred(c)) return i;
            }
            return -1;
        }

        private static int LastIndexOfTopLevel(string s, Func<char, bool> pred)
        {
            int last = -1;
            char close = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (close != '\0') { if (c == close) close = '\0'; continue; }
                if (c == '[') { close = ']'; continue; }
                if (c == '"') { close = '"'; continue; }
                if (pred(c)) last = i;
            }
            return last;
        }

        public static bool ShouldCommitOnChar(SqlCompletionItem item, string typedText, char ch)
        {
            if (item == null)
                return false;
            var m = Matcher.Match(item.FilterText, typedText);
            bool goodMatch = m == MatchKind.Exact || m == MatchKind.Prefix ||
                             (m == MatchKind.WordStart && Matcher.NormalizePattern(typedText).Length >= 2);
            if (!goodMatch || Matcher.NormalizePattern(typedText).Length == 0)
                return false;

            switch (ch)
            {
                case '.':
                    return item.Kind == SqlCompletionKind.Schema || item.Kind == SqlCompletionKind.Database ||
                           item.Kind == SqlCompletionKind.Table || item.Kind == SqlCompletionKind.View ||
                           item.Kind == SqlCompletionKind.Alias || item.Kind == SqlCompletionKind.Cte ||
                           item.Kind == SqlCompletionKind.TempTable || item.Kind == SqlCompletionKind.Synonym;
                case '(':
                    return item.Kind == SqlCompletionKind.Function || item.Kind == SqlCompletionKind.ScalarFunction ||
                           item.Kind == SqlCompletionKind.TableFunction || item.Kind == SqlCompletionKind.DataType;
                case ',':
                case ')':
                case ';':
                case '=':
                    return item.Kind != SqlCompletionKind.Keyword && item.Kind != SqlCompletionKind.Snippet &&
                           item.Kind != SqlCompletionKind.JoinCondition && item.Kind != SqlCompletionKind.TableHint;
                default:
                    return false;
            }
        }

        #endregion

        #region Contexto

        private sealed class Ctx
        {
            public CompletionContextKind Kind = CompletionContextKind.None;
            public bool Suggestion;
            public string Clause;
            public bool AfterOn;
            public bool AllowSubquery;
            public int ProcNameIndex = -1;
            public List<string> TargetParts;
            public string ObjectFilter;
        }

        private static bool IsReservedWord(SqlToken t) =>
            t.Kind == SqlTokenKind.Identifier && SqlKeywords.NotAlias.Contains(t.Text);

        private static bool IsValueLike(List<SqlToken> toks, int idx, int stmtStart)
        {
            var t = toks[idx];
            switch (t.Kind)
            {
                case SqlTokenKind.Number:
                case SqlTokenKind.String:
                case SqlTokenKind.CloseParen:
                case SqlTokenKind.Variable:
                case SqlTokenKind.QuotedIdentifier:
                    return true;
                case SqlTokenKind.Identifier:
                    return !SqlKeywords.NotAlias.Contains(t.Text) || t.IsAny("NULL", "CURRENT_TIMESTAMP", "CURRENT_USER");
                case SqlTokenKind.Operator:
                    if (t.Text == "*" && idx - 1 >= stmtStart)
                    {
                        var p = toks[idx - 1];
                        return p.Is("SELECT") || p.Kind == SqlTokenKind.Comma || p.Kind == SqlTokenKind.Dot || p.Is("DISTINCT");
                    }
                    return false;
                default:
                    return false;
            }
        }

        private Ctx DetermineContext(BatchAnalysis ba, SqlStatement stmt, int prevIdx, bool atStart)
        {
            var toks = ba.Tokens;
            var ctx = new Ctx();
            if (atStart || prevIdx < 0 || stmt == null)
            {
                ctx.Kind = CompletionContextKind.StatementStart;
                return ctx;
            }

            int sStart = stmt.StartIndex;
            var prev = toks[prevIdx];
            var pp = prevIdx - 1 >= sStart ? toks[prevIdx - 1] : null;
            string first = stmt.FirstKeyword ?? "";
            bool inRoutineHeader = (first == "CREATE" || first == "ALTER") &&
                                   !toks.Skip(sStart).Take(prevIdx - sStart + 1).Any(t => t.Is("AS") || t.Is("BEGIN"));

            if (prev.Kind == SqlTokenKind.Variable)
            {
                if (pp != null && (pp.Is("DECLARE") || (pp.Kind == SqlTokenKind.Comma && first == "DECLARE")))
                {
                    ctx.Kind = CompletionContextKind.DataType;
                    return ctx;
                }
                if (inRoutineHeader && (pp == null || pp.Kind == SqlTokenKind.Comma || pp.Kind == SqlTokenKind.OpenParen || pp.IsNameLike))
                {
                    ctx.Kind = CompletionContextKind.DataType;
                    return ctx;
                }
            }

            if (prev.Is("AS"))
            {
                int open = FindEnclosingOpenParen(toks, prevIdx, sStart);
                if (open > 0 && toks[open - 1].IsAny("CAST", "TRY_CAST", "PARSE", "TRY_PARSE"))
                {
                    ctx.Kind = CompletionContextKind.DataType;
                    return ctx;
                }
                if (pp != null && pp.Kind == SqlTokenKind.Variable)
                {
                    ctx.Kind = CompletionContextKind.DataType;
                    return ctx;
                }
                if (first == "CREATE" || first == "ALTER")
                {
                    ctx.Kind = CompletionContextKind.StatementStart;
                    return ctx;
                }
                ctx.Kind = CompletionContextKind.NewName;
                return ctx;
            }

            if (prev.Is("RETURNS")) { ctx.Kind = CompletionContextKind.DataType; return ctx; }
            if (prev.Is("USE")) { ctx.Kind = CompletionContextKind.Database; return ctx; }
            if (prev.IsAny("EXEC", "EXECUTE")) { ctx.Kind = CompletionContextKind.Procedure; ctx.Clause = "EXEC"; return ctx; }
            if (prev.Is("DECLARE")) { ctx.Kind = CompletionContextKind.NewName; return ctx; }

            if (prev.IsAny("TABLE", "VIEW", "PROCEDURE", "PROC", "FUNCTION", "TRIGGER", "SYNONYM", "TYPE", "INDEX") && pp != null)
            {
                if (pp.Is("CREATE") || (pp.Is("ALTER") && first == "CREATE"))
                {
                    ctx.Kind = CompletionContextKind.NewName;
                    return ctx;
                }
                if (pp.IsAny("DROP", "ALTER", "TRUNCATE"))
                {
                    ctx.Kind = CompletionContextKind.TableSource;
                    ctx.Clause = "TABLE";
                    ctx.ObjectFilter = prev.Text.ToUpperInvariant();
                    return ctx;
                }
            }

            if (prev.Is("EXISTS") && pp != null && pp.Is("IF") && prevIdx - 2 >= sStart &&
                toks[prevIdx - 2].IsAny("TABLE", "VIEW", "PROCEDURE", "PROC", "FUNCTION"))
            {
                ctx.Kind = CompletionContextKind.TableSource;
                ctx.Clause = "TABLE";
                ctx.ObjectFilter = toks[prevIdx - 2].Text.ToUpperInvariant();
                return ctx;
            }

            int depth = 0;
            for (int j = prevIdx; j >= sStart; j--)
            {
                var tk = toks[j];
                if (tk.Kind == SqlTokenKind.CloseParen) { depth++; continue; }
                if (tk.Kind == SqlTokenKind.OpenParen)
                {
                    if (depth > 0) { depth--; continue; }
                    return FromEnclosingParen(toks, j, prevIdx, stmt, ctx);
                }
                if (depth > 0 || tk.Kind != SqlTokenKind.Identifier)
                    continue;

                string kw = tk.Text.ToUpperInvariant();
                switch (kw)
                {
                    case "FROM":
                    case "JOIN":
                    case "APPLY":
                    case "INTO":
                    case "MERGE":
                    case "USING":
                        return AfterTableKeyword(toks, j, prevIdx, kw, ctx);

                    case "UPDATE":
                        if (j > sStart && toks[j - 1].IsAny("THEN", "ON", "FOR", "AFTER", "OF")) continue;
                        return AfterTableKeyword(toks, j, prevIdx, kw, ctx);

                    case "TABLE":
                        if (j > 0 && toks[j - 1].IsAny("TRUNCATE", "DROP", "ALTER"))
                            return AfterTableKeyword(toks, j, prevIdx, kw, ctx);
                        continue;

                    case "DELETE":
                    case "INSERT":
                        if (j == prevIdx)
                        {
                            ctx.Kind = CompletionContextKind.TableSource;
                            ctx.Clause = kw;
                            return ctx;
                        }
                        continue;

                    case "EXEC":
                    case "EXECUTE":
                        if (j == prevIdx)
                        {
                            ctx.Kind = CompletionContextKind.Procedure;
                            return ctx;
                        }
                        ctx.ProcNameIndex = j + 1;
                        if (prev.Kind == SqlTokenKind.Operator && prev.Text == "=")
                        {
                            ctx.Kind = CompletionContextKind.Expression;
                            return ctx;
                        }
                        ctx.Kind = CompletionContextKind.ProcedureParameters;
                        ctx.Suggestion = true;
                        return ctx;

                    case "USE":
                        ctx.Kind = CompletionContextKind.Database;
                        return ctx;

                    case "UNION":
                    case "EXCEPT":
                    case "INTERSECT":
                        ctx.Kind = CompletionContextKind.StatementStart;
                        return ctx;

                    case "GROUP":
                    case "ORDER":
                        ctx.Kind = CompletionContextKind.AfterExpression;
                        return ctx;

                    case "SELECT":
                    case "WHERE":
                    case "ON":
                    case "AND":
                    case "OR":
                    case "HAVING":
                    case "BY":
                    case "SET":
                    case "WHEN":
                    case "THEN":
                    case "ELSE":
                    case "CASE":
                    case "NOT":
                    case "BETWEEN":
                    case "LIKE":
                    case "IS":
                    case "IN":
                    case "EXISTS":
                    case "RETURN":
                    case "PRINT":
                    case "IF":
                    case "WHILE":
                    case "VALUES":
                    case "OUTPUT":
                    case "TOP":
                    case "DISTINCT":
                    case "ALL":
                    case "ANY":
                    case "SOME":
                    case "ESCAPE":
                    case "END":
                    case "DECLARE":
                    case "THROW":
                    case "RAISERROR":
                        return InExpression(toks, j, prevIdx, kw, ctx, sStart);
                }
            }

            ctx.Kind = IsValueLike(toks, prevIdx, sStart) ? CompletionContextKind.AfterExpression : CompletionContextKind.StatementStart;
            return ctx;
        }

        private static int FindEnclosingOpenParen(List<SqlToken> toks, int fromIdx, int stmtStart)
        {
            int depth = 0;
            for (int j = fromIdx; j >= stmtStart; j--)
            {
                if (toks[j].Kind == SqlTokenKind.CloseParen) depth++;
                else if (toks[j].Kind == SqlTokenKind.OpenParen)
                {
                    if (depth == 0) return j;
                    depth--;
                }
            }
            return -1;
        }

        /// <summary>O token é o "*" de "SELECT *", ", *", "a.*", "TOP 10 *" ou "TOP (10) *" (não uma multiplicação)?</summary>
        private static bool IsSelectStar(List<SqlToken> toks, int idx)
        {
            if (idx < 1 || toks[idx].Text != "*")
                return false;
            var before = toks[idx - 1];
            if (before.Is("SELECT") || before.Is("DISTINCT") || before.Is("ALL") ||
                before.Kind == SqlTokenKind.Comma || before.Kind == SqlTokenKind.Dot)
                return true;
            if (before.Kind == SqlTokenKind.Number && idx >= 2 && toks[idx - 2].Is("TOP"))
                return true;
            if (before.Kind == SqlTokenKind.CloseParen)
            {
                int open = MatchOpenBackward(toks, idx - 1);
                return open > 0 && toks[open - 1].Is("TOP");
            }
            return false;
        }

        private static Ctx InExpression(List<SqlToken> toks, int j, int prevIdx, string kw, Ctx ctx, int sStart)
        {
            ctx.Clause = kw;
            if (j == prevIdx)
            {
                if (kw == "TOP")
                {
                    ctx.Kind = CompletionContextKind.None;
                    return ctx;
                }
                ctx.Kind = CompletionContextKind.Expression;
                ctx.AfterOn = kw == "ON";
                ctx.AllowSubquery = kw == "EXISTS" || kw == "IN";
                return ctx;
            }

            var prev = toks[prevIdx];
            if (IsValueLike(toks, prevIdx, sStart))
            {
                if (prev.Kind == SqlTokenKind.Number && prevIdx - 1 >= 0 && toks[prevIdx - 1].Is("TOP"))
                {
                    ctx.Kind = CompletionContextKind.Expression;
                    return ctx;
                }
                if (prev.Kind == SqlTokenKind.CloseParen)
                {
                    int open = MatchOpenBackward(toks, prevIdx);
                    if (open > 0 && toks[open - 1].Is("TOP"))
                    {
                        ctx.Kind = CompletionContextKind.Expression;
                        return ctx;
                    }
                }
                ctx.Kind = CompletionContextKind.AfterExpression;
                // na lista do SELECT, depois de uma expressão o usuário pode digitar um alias novo: seleção suave.
                // Depois de "*" ou "a.*" não existe alias, então a seleção é normal (Enter confirma "FROM").
                ctx.Suggestion = (kw == "SELECT" || kw == "DISTINCT" || kw == "TOP") && !IsSelectStar(toks, prevIdx);
                return ctx;
            }

            ctx.Kind = CompletionContextKind.Expression;
            return ctx;
        }

        private static int MatchOpenBackward(List<SqlToken> toks, int closeIdx)
        {
            int depth = 0;
            for (int k = closeIdx; k >= 0; k--)
            {
                if (toks[k].Kind == SqlTokenKind.CloseParen) depth++;
                else if (toks[k].Kind == SqlTokenKind.OpenParen)
                {
                    depth--;
                    if (depth == 0) return k;
                }
            }
            return -1;
        }

        private static Ctx AfterTableKeyword(List<SqlToken> toks, int j, int prevIdx, string kw, Ctx ctx)
        {
            ctx.Clause = kw;
            if (j == prevIdx)
            {
                if (kw == "INTO" && j > 0 && !toks[j - 1].IsAny("INSERT", "MERGE"))
                {
                    ctx.Kind = CompletionContextKind.NewName; // SELECT ... INTO novaTabela
                    return ctx;
                }
                ctx.Kind = CompletionContextKind.TableSource;
                return ctx;
            }

            var prev = toks[prevIdx];
            if (prev.Kind == SqlTokenKind.Comma)
            {
                ctx.Kind = kw == "FROM" || kw == "TABLE" ? CompletionContextKind.TableSource : CompletionContextKind.Expression;
                return ctx;
            }

            int k = j + 1;
            if (kw == "MERGE" && k <= prevIdx && toks[k].Is("INTO")) k++;
            if (k <= prevIdx && toks[k].Is("TOP") && k + 1 <= prevIdx && toks[k + 1].Kind == SqlTokenKind.OpenParen)
            {
                int c = ScriptAnalyzer.MatchParen(toks, k + 1, prevIdx + 1);
                k = c < 0 ? prevIdx + 1 : c + 1;
            }

            if (k <= prevIdx)
            {
                // pula a fonte: nome multipartes / variável / (subconsulta)
                bool skipped = false;
                if (toks[k].Kind == SqlTokenKind.Variable)
                {
                    k++;
                    skipped = true;
                }
                else if (toks[k].IsNameLike && !IsReservedWord(toks[k]))
                {
                    k++;
                    while (k <= prevIdx && toks[k].Kind == SqlTokenKind.Dot)
                    {
                        k++;
                        if (k <= prevIdx && toks[k].IsNameLike) k++;
                    }
                    skipped = true;
                }
                else if (toks[k].Kind == SqlTokenKind.OpenParen)
                {
                    int c = ScriptAnalyzer.MatchParen(toks, k, prevIdx + 1);
                    k = c < 0 ? prevIdx + 1 : c + 1;
                    skipped = true;
                }

                if (skipped)
                {
                    if (k <= prevIdx && toks[k].Kind == SqlTokenKind.OpenParen)
                    {
                        int c = ScriptAnalyzer.MatchParen(toks, k, prevIdx + 1);
                        k = c < 0 ? prevIdx + 1 : c + 1;
                    }
                    if (k > prevIdx)
                    {
                        // logo após o nome: posição de alias
                        ctx.Kind = CompletionContextKind.AfterTableSource;
                        ctx.Suggestion = kw != "INTO" && kw != "TABLE";
                        return ctx;
                    }
                }
            }

            ctx.Kind = CompletionContextKind.AfterTableSource;
            return ctx;
        }

        private static Ctx FromEnclosingParen(List<SqlToken> toks, int open, int prevIdx, SqlStatement stmt, Ctx ctx)
        {
            var before = open - 1 >= 0 ? toks[open - 1] : null;
            var prev = toks[prevIdx];
            bool justOpened = prevIdx == open;
            int sStart = stmt.StartIndex;

            if (before == null)
            {
                ctx.Kind = justOpened ? CompletionContextKind.StatementStart : CompletionContextKind.Expression;
                return ctx;
            }

            if (before.IsAny("IN", "EXISTS", "ANY", "SOME", "ALL"))
            {
                ctx.Kind = CompletionContextKind.Expression;
                ctx.AllowSubquery = true;
                return ctx;
            }

            if (before.IsAny("FROM", "JOIN", "APPLY", "AS") && justOpened)
            {
                ctx.Kind = CompletionContextKind.StatementStart;
                return ctx;
            }

            if (before.Is("WITH"))
            {
                ctx.Kind = CompletionContextKind.TableHint;
                return ctx;
            }

            if (before.IsAny("CONVERT", "TRY_CONVERT") && justOpened)
            {
                ctx.Kind = CompletionContextKind.DataType;
                return ctx;
            }

            // DECLARE @t TABLE (  /  CREATE TABLE x (
            bool columnDefs = (before.Is("TABLE") && open - 2 >= 0 && toks[open - 2].Kind == SqlTokenKind.Variable);
            List<string> nameParts = null;
            int ns = open - 1;
            if (before.IsNameLike && !IsReservedWord(before))
            {
                nameParts = new List<string> { before.Value };
                while (ns - 2 >= 0 && toks[ns - 1].Kind == SqlTokenKind.Dot && toks[ns - 2].IsNameLike)
                {
                    ns -= 2;
                    nameParts.Insert(0, toks[ns].Value);
                }
                var kwb = ns - 1 >= 0 ? toks[ns - 1] : null;
                if (kwb != null && kwb.IsAny("INTO", "INSERT"))
                {
                    ctx.Kind = CompletionContextKind.InsertColumns;
                    ctx.TargetParts = nameParts;
                    ctx.Suggestion = !(prev.Kind == SqlTokenKind.OpenParen || prev.Kind == SqlTokenKind.Comma);
                    return ctx;
                }
                if (kwb != null && kwb.Is("TABLE") && ns - 2 >= 0 && toks[ns - 2].Is("CREATE"))
                    columnDefs = true;
            }

            if (before.Is("INSERT"))
            {
                // MERGE ... WHEN NOT MATCHED THEN INSERT (
                var target = stmt.Tables.FirstOrDefault(t => t.IntroducedBy == "MERGE" || t.IntroducedBy == "INTO");
                if (target != null)
                {
                    ctx.Kind = CompletionContextKind.InsertColumns;
                    ctx.TargetParts = target.NameParts;
                    return ctx;
                }
            }

            if (columnDefs)
            {
                if (prev.Kind == SqlTokenKind.OpenParen || prev.Kind == SqlTokenKind.Comma)
                    ctx.Kind = CompletionContextKind.NewName;
                else if (prev.IsNameLike && prevIdx - 1 >= 0 &&
                         (toks[prevIdx - 1].Kind == SqlTokenKind.OpenParen || toks[prevIdx - 1].Kind == SqlTokenKind.Comma))
                    ctx.Kind = CompletionContextKind.DataType;
                else
                    ctx.Kind = CompletionContextKind.AfterExpression;
                return ctx;
            }

            if (justOpened && before.Is("VALUES"))
            {
                ctx.Kind = CompletionContextKind.Expression;
                return ctx;
            }

            ctx.Kind = !justOpened && IsValueLike(toks, prevIdx, sStart)
                ? CompletionContextKind.AfterExpression
                : CompletionContextKind.Expression;
            ctx.AllowSubquery = justOpened;
            return ctx;
        }

        #endregion

        #region Resolução de tabelas

        private sealed class ResolvedSource
        {
            public TableReference Ref;
            public DbObject Object;
            public DatabaseMetadata Db;
            public List<KeyValuePair<string, ColumnInfo>> Columns = new List<KeyValuePair<string, ColumnInfo>>();
            public string Description;
        }

        private static ResolvedSource Resolve(TableReference r, IMetadataProvider md, BatchAnalysis ba)
        {
            var rs = new ResolvedSource { Ref = r };
            switch (r.Kind)
            {
                case TableRefKind.Cte:
                case TableRefKind.Derived:
                    if (r.KnownColumns != null)
                        foreach (var c in r.KnownColumns) rs.Columns.Add(new KeyValuePair<string, ColumnInfo>(c, null));
                    rs.Description = r.Kind == TableRefKind.Cte ? "CTE" : "subconsulta";
                    break;

                case TableRefKind.TempTable:
                    if (ba.TempTables.TryGetValue(r.ObjectName, out var tt))
                        foreach (var c in tt.Columns) rs.Columns.Add(new KeyValuePair<string, ColumnInfo>(c, null));
                    rs.Description = "tabela temporária";
                    break;

                case TableRefKind.TableVariable:
                    if (ba.TableVariables.TryGetValue(r.ObjectName, out var tv))
                        foreach (var c in tv.Columns) rs.Columns.Add(new KeyValuePair<string, ColumnInfo>(c, null));
                    rs.Description = "variável de tabela";
                    break;

                default:
                    var dbName = r.DatabaseName;
                    rs.Db = string.IsNullOrEmpty(dbName) ? md.GetDatabase(null) : md.GetDatabase(dbName);
                    var schema = r.SchemaName;
                    rs.Object = rs.Db?.FindObject(string.IsNullOrEmpty(schema) ? null : schema, r.ObjectName);
                    if (rs.Object != null && rs.Object.Type == DbObjectType.Synonym && !string.IsNullOrEmpty(rs.Object.BaseObjectName))
                    {
                        // [servidor.]banco.schema.objeto: com 3 partes, o objeto base está em OUTRO banco;
                        // com 4 (servidor vinculado) não há como resolver, fica o próprio sinônimo
                        var parts = SplitName(rs.Object.BaseObjectName);
                        if (parts.Count >= 1 && parts.Count <= 3)
                        {
                            var baseDb = parts.Count == 3 && !string.IsNullOrEmpty(parts[0]) ? md.GetDatabase(parts[0]) : rs.Db;
                            var baseSchema = parts.Count >= 2 && !string.IsNullOrEmpty(parts[parts.Count - 2]) ? parts[parts.Count - 2] : null;
                            var baseObj = baseDb?.FindObject(baseSchema, parts[parts.Count - 1]);
                            if (baseObj != null)
                            {
                                rs.Object = baseObj;
                                rs.Db = baseDb;
                            }
                        }
                    }
                    if (rs.Object != null)
                    {
                        foreach (var c in md.GetColumns(rs.Db, rs.Object))
                            rs.Columns.Add(new KeyValuePair<string, ColumnInfo>(c.Name, c));
                        rs.Description = rs.Object.TypeDescription + " " + rs.Object.FullName;
                    }
                    break;
            }
            return rs;
        }

        private static List<string> SplitName(string multipart)
        {
            // preserva partes vazias: "Crm..Clientes" -> [Crm, "", Clientes]
            var parts = new List<string>();
            bool expectName = true;
            foreach (var t in SqlTokenizer.Tokenize(multipart ?? ""))
            {
                if (t.IsNameLike) { parts.Add(t.Value); expectName = false; }
                else if (t.Kind == SqlTokenKind.Dot) { if (expectName) parts.Add(string.Empty); expectName = true; }
            }
            return parts;
        }

        #endregion

        #region Geração dos itens

        public CompletionResult GetCompletions(string text, int caret, IMetadataProvider md)
        {
            text = text ?? string.Empty;
            md = md ?? EmptyMetadataProvider.Instance;
            caret = Math.Max(0, Math.Min(caret, text.Length));
            _version = null;

            if (SqlTokenizer.IsInsideCommentOrString(text, caret))
                return CompletionResult.Empty;

            // só sugere o que existe na versão do servidor / nível de compatibilidade do banco
            _version = md.GetDatabase(null)?.EffectiveVersion;

            IdentifierHelper.FindWordSpan(text, caret, out int ws, out int we);
            string prefix = text.Substring(ws, caret - ws);

            List<string> qualifier = null;
            int anchor = ws;
            if (ws > 0 && text[ws - 1] == '.')
            {
                var q = IdentifierHelper.ReadQualifierBackward(text, ws - 1, out int qs);
                if (q.Count > 0)
                {
                    qualifier = q;
                    anchor = qs;
                }
            }

            var ba = ScriptAnalyzer.Analyze(text, caret);
            var toks = ba.Tokens;
            int prevIdx = ba.LastTokenIndexBefore(anchor);
            int wi = prevIdx + 1;

            SqlStatement stmt;
            if (wi < toks.Count && toks[wi].Start == anchor)
                stmt = ba.StatementContaining(wi);
            else if (prevIdx >= 0 && toks[prevIdx].Kind != SqlTokenKind.Semicolon)
                stmt = ba.StatementContaining(prevIdx);
            else
                stmt = null;

            bool atStart = stmt == null || prevIdx < stmt.StartIndex;
            var ctx = DetermineContext(ba, stmt, prevIdx, atStart);

            var scope = (stmt?.Tables ?? new List<TableReference>())
                .Where(r => r.Position != anchor && r.AliasPosition != ws)
                .ToList();

            var items = new List<SqlCompletionItem>();
            var result = new CompletionResult(ws, we - ws, items, qualifier != null ? CompletionContextKind.QualifiedMember : ctx.Kind)
            {
                Prefix = prefix,
                SuggestionMode = ctx.Suggestion,
                DebugInfo = $"ctx={ctx.Kind} clause={ctx.Clause} qual={(qualifier == null ? "-" : string.Join(".", qualifier))} stmt={stmt?.FirstKeyword} refs={string.Join(",", scope)}",
            };

            if (qualifier != null)
            {
                AddQualifiedMembers(items, qualifier, ctx, scope, stmt, ba, md, prefix);
            }
            else if (prefix.StartsWith("@", StringComparison.Ordinal) && ctx.Kind != CompletionContextKind.NewName && ctx.Kind != CompletionContextKind.DataType)
            {
                if (ctx.Kind == CompletionContextKind.ProcedureParameters)
                    AddProcedureParameters(items, ctx, ba, md, prevIdx);
                if (ctx.Kind == CompletionContextKind.TableSource)
                    AddTableVariables(items, ba);
                AddVariables(items, ba, ws);
                result.SuggestionMode = ctx.Kind == CompletionContextKind.ProcedureParameters && items.Count == 0;
            }
            else
            {
                BuildForContext(items, ctx, scope, stmt, ba, md, prefix, prevIdx, ws);
            }

            if (prefix.StartsWith("[", StringComparison.Ordinal))
                ApplyBracketStyle(items);

            Deduplicate(items);
            return result;
        }

        private void BuildForContext(List<SqlCompletionItem> items, Ctx ctx, List<TableReference> scope, SqlStatement stmt,
            BatchAnalysis ba, IMetadataProvider md, string prefix, int prevIdx, int ws)
        {
            var db = md.GetDatabase(null);
            switch (ctx.Kind)
            {
                case CompletionContextKind.StatementStart:
                    AddKeywords(items, SqlKeywords.Keywords, PKeyword, prefix);
                    AddSnippets(items, prefix);
                    break;

                case CompletionContextKind.Expression:
                    if (ctx.AfterOn)
                        AddJoinConditions(items, scope, prevIdx, ba, md);
                    if (ctx.Clause == "SELECT" || ctx.Clause == "DISTINCT" || ctx.Clause == "TOP")
                        AddStarExpansion(items, scope.Where(r => !r.IsInsertTarget).ToList(), ba, md);
                    AddColumnsInScope(items, scope, ba, md);
                    AddAliases(items, scope);
                    AddUserFunctions(items, db, scalarOnly: true);
                    AddFunctions(items, prefix);
                    AddKeywords(items, SqlKeywords.Keywords, PKeyword, prefix);
                    AddSnippets(items, prefix);
                    break;

                case CompletionContextKind.AfterExpression:
                    AddKeywords(items, SqlKeywords.AfterExpressionKeywords, PKeyword - 6, prefix);
                    AddSnippets(items, prefix);
                    break;

                case CompletionContextKind.TableSource:
                    if (ctx.Clause == "DELETE") AddKeywords(items, new[] { "FROM", "TOP" }, PTable - 2, prefix);
                    if (ctx.Clause == "INSERT") AddKeywords(items, new[] { "INTO" }, PTable - 2, prefix);
                    AddTableSources(items, ctx, stmt, scope, ba, md, prefix);
                    break;

                case CompletionContextKind.AfterTableSource:
                    AddKeywords(items, SqlKeywords.AfterTableSourceKeywords, PKeyword - 6, prefix);
                    AddSnippets(items, prefix);
                    break;

                case CompletionContextKind.Procedure:
                    AddProcedures(items, db, md, prefix);
                    break;

                case CompletionContextKind.ProcedureParameters:
                    AddProcedureParameters(items, ctx, ba, md, prevIdx);
                    AddKeywords(items, new[] { "WITH RECOMPILE", "OUTPUT" }, PKeyword, prefix);
                    break;

                case CompletionContextKind.Database:
                    foreach (var name in md.GetDatabaseNames())
                        items.Add(new SqlCompletionItem(name, IdentifierHelper.Quote(name), SqlCompletionKind.Database, PDatabase - 9)
                        { Description = "banco de dados " + name });
                    break;

                case CompletionContextKind.DataType:
                    foreach (var t in SqlKeywords.DataTypes)
                    {
                        if (!SqlKeywords.IsAvailable(t, _version)) continue;
                        var shown = IdentifierHelper.ApplyKeywordCase(t, _options.KeywordCase, prefix);
                        items.Add(new SqlCompletionItem(shown, shown, SqlCompletionKind.DataType, PDataType) { Description = "tipo de dados" });
                    }
                    if (db != null)
                        foreach (var ut in db.UserTypes)
                            items.Add(new SqlCompletionItem(ut.Name, IdentifierHelper.Quote(ut.Schema) + "." + IdentifierHelper.Quote(ut.Name),
                                SqlCompletionKind.DataType, PDataType + 1)
                            { Suffix = ut.Schema, Description = (ut.IsTableType ? "tipo tabela " : "tipo do usuário ") + ut.Schema + "." + ut.Name });
                    break;

                case CompletionContextKind.InsertColumns:
                    AddInsertColumns(items, ctx, ba, md);
                    break;

                case CompletionContextKind.TableHint:
                    foreach (var h in SqlKeywords.TableHints)
                    {
                        var shown = IdentifierHelper.ApplyKeywordCase(h, _options.KeywordCase, prefix);
                        items.Add(new SqlCompletionItem(shown, shown, SqlCompletionKind.TableHint, PKeyword) { Description = "dica de tabela" });
                    }
                    break;
            }
        }

        private void AddKeywords(List<SqlCompletionItem> items, IEnumerable<string> keywords, int priority, string prefix)
        {
            foreach (var k in keywords)
            {
                if (!SqlKeywords.IsAvailable(k, _version)) { AddCompatEquivalent(items, k, prefix, priority); continue; }
                var shown = IdentifierHelper.ApplyKeywordCase(k, _options.KeywordCase, prefix);
                items.Add(new SqlCompletionItem(shown, shown, SqlCompletionKind.Keyword, priority) { Description = "palavra-chave" });
            }
        }

        /// <summary>
        /// Função/comando que não existe na versão do banco: oferece o equivalente compatível (ex.: IIF -> CASE WHEN no
        /// SQL 2008). Sem equivalente possível, nada é sugerido.
        /// </summary>
        private void AddCompatEquivalent(List<SqlCompletionItem> items, string name, string prefix, int priority)
        {
            var eq = CompatibilityCatalog.Find(name);
            if (eq == null)
                return;
            var shown = IdentifierHelper.ApplyKeywordCase(name, _options.KeywordCase, prefix);
            items.Add(new SqlCompletionItem(shown, eq.Text, SqlCompletionKind.Snippet, priority)
            {
                Suffix = "equivalente SQL " + VersionName(_version),
                Description = eq.Note + "\n\nSerá inserido:\n" + eq.Text.Replace(SnippetCatalog.CaretMarker, ""),
            });
        }

        private static string VersionName(int? v)
        {
            switch (v)
            {
                case 9: return "2005";
                case 10: return "2008";
                case 11: return "2012";
                case 12: return "2014";
                case 13: return "2016";
                case 14: return "2017";
                case 15: return "2019";
                case 16: return "2022";
                default: return v?.ToString() ?? "";
            }
        }

        private void AddFunctions(List<SqlCompletionItem> items, string prefix)
        {
            foreach (var f in SqlKeywords.Functions)
            {
                if (!SqlKeywords.IsAvailable(f.Name, _version)) { AddCompatEquivalent(items, f.Name, prefix, PFunction); continue; }
                var shown = IdentifierHelper.ApplyKeywordCase(f.Name, _options.KeywordCase, prefix);
                var insert = f.NoArgs && _options.CompleteParenthesesForNoArgFunctions ? shown + "()" : shown;
                items.Add(new SqlCompletionItem(shown, insert, SqlCompletionKind.Function, PFunction)
                {
                    Description = f.Signature + "\n" + f.Description,
                });
            }
        }

        private void AddSnippets(List<SqlCompletionItem> items, string prefix)
        {
            if (Matcher.NormalizePattern(prefix).Length == 0)
                return;
            var all = new Dictionary<string, SqlSnippet>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in SnippetCatalog.Defaults)
                if (s.AppliesTo(_version)) all[s.Shortcut] = s;
            foreach (var s in _options.ExtraSnippets) all[s.Shortcut] = s;
            foreach (var s in all.Values)
            {
                items.Add(new SqlCompletionItem(s.Shortcut, s.Text, SqlCompletionKind.Snippet, PSnippet)
                {
                    Suffix = s.Description,
                    Description = SnippetDescription(s),
                });
            }
        }

        /// <summary>"Snippet: descrição" e, se for diferente da descrição, o texto que será inserido.</summary>
        internal static string SnippetDescription(SqlSnippet s)
        {
            string text = (s.Text ?? string.Empty).Replace(SnippetCatalog.CaretMarker, "");
            string title = "Snippet: " + s.Description;
            return string.Equals(text.Trim(), (s.Description ?? string.Empty).Trim(), StringComparison.Ordinal)
                ? title
                : title + "\n\n" + text;
        }

        private static void AddVariables(List<SqlCompletionItem> items, BatchAnalysis ba, int wordStart)
        {
            foreach (var v in ba.Variables.Values)
            {
                if (v.Position == wordStart) continue;
                items.Add(new SqlCompletionItem(v.Name, v.Name, SqlCompletionKind.Variable, PVariable)
                {
                    Suffix = v.DataType,
                    Description = "variável " + v.Name + (v.DataType != null ? " " + v.DataType : ""),
                });
            }
            foreach (var sv in SqlKeywords.SystemVariables)
                items.Add(new SqlCompletionItem(sv, sv, SqlCompletionKind.SystemVariable, PSysVar) { Description = "variável de sistema" });
        }

        private static void AddTableVariables(List<SqlCompletionItem> items, BatchAnalysis ba)
        {
            foreach (var tv in ba.TableVariables.Values)
                items.Add(new SqlCompletionItem(tv.Name, tv.Name, SqlCompletionKind.TableVariable, PLocalTable)
                {
                    Description = "variável de tabela: " + string.Join(", ", tv.Columns),
                });
        }

        private void AddColumnsInScope(List<SqlCompletionItem> items, List<TableReference> scope, BatchAnalysis ba, IMetadataProvider md)
        {
            var sources = scope.Where(r => !r.IsInsertTarget).Select(r => Resolve(r, md, ba)).ToList();
            if (sources.Count == 0)
                return;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sources)
                foreach (var c in s.Columns.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase))
                    counts[c] = counts.TryGetValue(c, out var n) ? n + 1 : 1;

            foreach (var s in sources)
            {
                string exposed = s.Ref.ExposedName;
                foreach (var col in s.Columns)
                {
                    bool ambiguous = counts[col.Key] > 1;
                    string insert = ambiguous && !string.IsNullOrEmpty(exposed)
                        ? IdentifierHelper.Quote(exposed) + "." + IdentifierHelper.Quote(col.Key)
                        : IdentifierHelper.Quote(col.Key);
                    items.Add(new SqlCompletionItem(col.Key, insert, SqlCompletionKind.Column, PColumn)
                    {
                        Suffix = sources.Count > 1 ? exposed : col.Value?.DataType,
                        Description = (exposed ?? "") + "." + col.Key + (col.Value != null ? "  " + col.Value.Describe() : "") +
                                      (s.Description != null ? "\n" + s.Description : ""),
                    });
                }
            }
        }

        private static void AddAliases(List<SqlCompletionItem> items, List<TableReference> scope)
        {
            foreach (var r in scope.Where(r => !r.IsInsertTarget))
            {
                var name = r.ExposedName;
                if (string.IsNullOrEmpty(name)) continue;
                items.Add(new SqlCompletionItem(name, IdentifierHelper.Quote(name), SqlCompletionKind.Alias, PAlias)
                {
                    Suffix = r.Alias != null ? string.Join(".", r.NameParts) : null,
                    Description = r.Alias != null ? "alias de " + (r.NameParts.Count > 0 ? string.Join(".", r.NameParts) : "subconsulta") : "tabela " + name,
                });
            }
        }

        private void AddStarExpansion(List<SqlCompletionItem> items, List<TableReference> scope, BatchAnalysis ba, IMetadataProvider md)
        {
            var text = BuildColumnList(scope, ba, md, qualify: scope.Count > 1, ", ");
            if (string.IsNullOrEmpty(text))
                return;
            items.Add(new SqlCompletionItem("* (todas as colunas)", text, SqlCompletionKind.Column, PStar)
            {
                FilterText = "*",
                Description = "Insere a lista de colunas:\n" + text,
            });
        }

        /// <summary>Lista de colunas das fontes (usada por "*" e pela expansão de SELECT *).</summary>
        internal static string BuildColumnList(List<TableReference> scope, BatchAnalysis ba, IMetadataProvider md, bool qualify, string separator)
        {
            var parts = new List<string>();
            foreach (var r in scope)
            {
                var s = Resolve(r, md, ba);
                foreach (var c in s.Columns)
                    parts.Add(qualify && !string.IsNullOrEmpty(r.ExposedName)
                        ? IdentifierHelper.Quote(r.ExposedName) + "." + IdentifierHelper.Quote(c.Key)
                        : IdentifierHelper.Quote(c.Key));
            }
            return string.Join(separator, parts);
        }

        private static void AddUserFunctions(List<SqlCompletionItem> items, DatabaseMetadata db, bool scalarOnly)
        {
            if (db == null) return;
            foreach (var o in db.Objects)
            {
                if (o.IsSystem) continue;
                if (o.Type != DbObjectType.ScalarFunction && o.Type != DbObjectType.AggregateFunction &&
                    (scalarOnly || o.Type != DbObjectType.TableFunction))
                    continue;
                items.Add(new SqlCompletionItem(o.Name, IdentifierHelper.Quote(o.Schema) + "." + IdentifierHelper.Quote(o.Name),
                    SqlCompletionKind.ScalarFunction, PUserFunc)
                {
                    Suffix = o.Schema,
                    Description = DescribeObject(o, null),
                });
            }
        }

        private void AddTableSources(List<SqlCompletionItem> items, Ctx ctx, SqlStatement stmt, List<TableReference> scope,
            BatchAnalysis ba, IMetadataProvider md, string prefix)
        {
            bool alias = _options.AutoAlias && (ctx.Clause == "FROM" || ctx.Clause == "JOIN" || ctx.Clause == "APPLY") && ctx.ObjectFilter == null;
            var existingNames = scope.Select(r => r.ExposedName).Where(n => n != null).ToList();

            string WithAlias(string insert, string name) =>
                alias ? insert + " " + IdentifierHelper.GenerateAlias(name, existingNames) : insert;

            if (ctx.ObjectFilter == null)
            {
                if (stmt != null)
                    foreach (var cte in stmt.Ctes)
                        items.Add(new SqlCompletionItem(cte.Name, WithAlias(IdentifierHelper.Quote(cte.Name), cte.Name), SqlCompletionKind.Cte, PLocalTable)
                        { Suffix = "CTE", Description = "CTE " + cte.Name + ": " + string.Join(", ", cte.Columns) });

                foreach (var tt in ba.TempTables.Values)
                    items.Add(new SqlCompletionItem(tt.Name, WithAlias(tt.Name, tt.Name), SqlCompletionKind.TempTable, PLocalTable)
                    { Suffix = "temp", Description = "tabela temporária " + tt.Name + ": " + string.Join(", ", tt.Columns) });

                if (prefix.StartsWith("@", StringComparison.Ordinal))
                    AddTableVariables(items, ba);
            }

            var db = md.GetDatabase(null);
            if (db != null)
            {
                foreach (var o in db.Objects)
                {
                    if (o.IsSystem) continue;
                    if (!MatchesFilter(o, ctx.ObjectFilter)) continue;
                    string insert = ObjectInsertText(o, db);
                    SqlCompletionKind kind;
                    int prio;
                    switch (o.Type)
                    {
                        case DbObjectType.Table: kind = SqlCompletionKind.Table; prio = PTable; break;
                        case DbObjectType.View: kind = SqlCompletionKind.View; prio = PView; break;
                        case DbObjectType.Synonym: kind = SqlCompletionKind.Synonym; prio = PView; break;
                        case DbObjectType.TableFunction: kind = SqlCompletionKind.TableFunction; prio = PTableFunc; break;
                        case DbObjectType.Procedure: kind = SqlCompletionKind.Procedure; prio = PProc; break;
                        default: kind = SqlCompletionKind.ScalarFunction; prio = PUserFunc; break;
                    }
                    if (o.Type == DbObjectType.TableFunction && ctx.ObjectFilter == null)
                        insert = IdentifierHelper.Quote(o.Schema) + "." + IdentifierHelper.Quote(o.Name) + "(" + SnippetCatalog.CaretMarker + ")";
                    else if (o.Type == DbObjectType.Table || o.Type == DbObjectType.View || o.Type == DbObjectType.Synonym)
                        insert = WithAlias(insert, o.Name);

                    items.Add(new SqlCompletionItem(o.Name, insert, kind, prio)
                    {
                        Suffix = o.Schema,
                        Description = DescribeObject(o, md.GetColumns(db, o)),
                    });
                }

                if (ctx.ObjectFilter == null)
                    foreach (var s in db.Schemas)
                        items.Add(new SqlCompletionItem(s, IdentifierHelper.Quote(s), SqlCompletionKind.Schema, PSchema) { Description = "schema " + s });
            }

            if (ctx.ObjectFilter == null)
                foreach (var name in md.GetDatabaseNames())
                    items.Add(new SqlCompletionItem(name, IdentifierHelper.Quote(name), SqlCompletionKind.Database, PDatabase) { Description = "banco de dados " + name });
        }

        private static bool MatchesFilter(DbObject o, string filter)
        {
            switch (filter)
            {
                case null:
                    return o.Type == DbObjectType.Table || o.Type == DbObjectType.View || o.Type == DbObjectType.Synonym || o.Type == DbObjectType.TableFunction;
                case "TABLE": return o.Type == DbObjectType.Table;
                case "VIEW": return o.Type == DbObjectType.View;
                case "PROCEDURE":
                case "PROC": return o.Type == DbObjectType.Procedure;
                case "FUNCTION": return o.Type == DbObjectType.ScalarFunction || o.Type == DbObjectType.TableFunction || o.Type == DbObjectType.AggregateFunction;
                case "SYNONYM": return o.Type == DbObjectType.Synonym;
                default: return false;
            }
        }

        private string ObjectInsertText(DbObject o, DatabaseMetadata db)
        {
            bool needSchema = _options.AlwaysQualifyWithSchema ||
                              !string.Equals(o.Schema, db.DefaultSchema, StringComparison.OrdinalIgnoreCase) ||
                              db.CountByName(o.Name) > 1 ||
                              o.Type == DbObjectType.ScalarFunction || o.Type == DbObjectType.TableFunction;
            return (needSchema ? IdentifierHelper.Quote(o.Schema) + "." : "") + IdentifierHelper.Quote(o.Name);
        }

        private static string DescribeObject(DbObject o, IReadOnlyList<ColumnInfo> cols)
        {
            var s = o.TypeDescription + " " + o.FullName;
            if (o.Parameters.Count > 0)
                s += "\n(" + string.Join(", ", o.Parameters.Select(p => p.ToString())) + ")";
            if (cols != null && cols.Count > 0)
            {
                s += "\n" + string.Join("\n", cols.Take(20).Select(c => "  " + c.Name + "  " + c.DataType + (c.IsPrimaryKey ? " (PK)" : "")));
                if (cols.Count > 20) s += $"\n  ... (+{cols.Count - 20})";
            }
            return s;
        }

        private void AddProcedures(List<SqlCompletionItem> items, DatabaseMetadata db, IMetadataProvider md, string prefix)
        {
            if (db != null)
            {
                foreach (var o in db.Objects.Where(o => o.Type == DbObjectType.Procedure))
                {
                    bool sysProc = o.IsSystem;
                    if (sysProc && !o.Name.StartsWith("sp_", StringComparison.OrdinalIgnoreCase) && !o.Name.StartsWith("xp_", StringComparison.OrdinalIgnoreCase))
                        continue;
                    items.Add(new SqlCompletionItem(o.Name, sysProc ? o.Name : ObjectInsertText(o, db), SqlCompletionKind.Procedure, sysProc ? PSystemObj : PProc)
                    {
                        Suffix = o.Schema,
                        Description = DescribeObject(o, null),
                        IsSystemObject = sysProc,
                    });
                }
                foreach (var s in db.Schemas)
                    items.Add(new SqlCompletionItem(s, IdentifierHelper.Quote(s), SqlCompletionKind.Schema, PSchema) { Description = "schema " + s });
            }
            foreach (var name in md.GetDatabaseNames())
                items.Add(new SqlCompletionItem(name, IdentifierHelper.Quote(name), SqlCompletionKind.Database, PDatabase) { Description = "banco de dados " + name });
        }

        private static void AddProcedureParameters(List<SqlCompletionItem> items, Ctx ctx, BatchAnalysis ba, IMetadataProvider md, int prevIdx)
        {
            if (ctx.ProcNameIndex < 0 || ctx.ProcNameIndex >= ba.Tokens.Count) return;
            var toks = ba.Tokens;
            int k = ctx.ProcNameIndex;
            // EXEC @ret = proc
            if (k + 1 < toks.Count && toks[k].Kind == SqlTokenKind.Variable && toks[k + 1].Text == "=") k += 2;
            if (k >= toks.Count || !toks[k].IsNameLike) return;
            var parts = new List<string> { toks[k].Value };
            k++;
            while (k + 1 < toks.Count && toks[k].Kind == SqlTokenKind.Dot && toks[k + 1].IsNameLike)
            {
                parts.Add(toks[k + 1].Value);
                k += 2;
            }

            var db = parts.Count >= 3 ? md.GetDatabase(parts[parts.Count - 3]) : md.GetDatabase(null);
            var proc = db?.FindObject(parts.Count >= 2 ? parts[parts.Count - 2] : null, parts[parts.Count - 1]);
            if (proc == null) return;

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = k; i <= prevIdx && i < toks.Count; i++)
                if (toks[i].Kind == SqlTokenKind.Variable && i + 1 < toks.Count && toks[i + 1].Text == "=")
                    used.Add(toks[i].Text);

            foreach (var p in proc.Parameters.Where(p => !string.IsNullOrEmpty(p.Name)))
            {
                if (used.Contains(p.Name)) continue;
                items.Add(new SqlCompletionItem(p.Name, p.Name + " = ", SqlCompletionKind.Parameter, PParam + p.Ordinal)
                {
                    Suffix = p.DataType + (p.IsOutput ? " OUTPUT" : ""),
                    Description = "parâmetro " + p + "\n" + proc.FullName,
                });
            }
        }

        private static void AddInsertColumns(List<SqlCompletionItem> items, Ctx ctx, BatchAnalysis ba, IMetadataProvider md)
        {
            if (ctx.TargetParts == null || ctx.TargetParts.Count == 0) return;
            var r = new TableReference { NameParts = ctx.TargetParts };
            if (r.ObjectName.StartsWith("#", StringComparison.Ordinal)) r.Kind = TableRefKind.TempTable;
            else if (r.ObjectName.StartsWith("@", StringComparison.Ordinal)) r.Kind = TableRefKind.TableVariable;
            var s = Resolve(r, md, ba);

            var insertable = s.Columns.Where(c => c.Value == null || (!c.Value.IsIdentity && !c.Value.IsComputed)).ToList();
            if (insertable.Count > 0)
                items.Add(new SqlCompletionItem("(todas as colunas)", string.Join(", ", insertable.Select(c => IdentifierHelper.Quote(c.Key))),
                    SqlCompletionKind.Column, PStar)
                {
                    FilterText = "*",
                    Description = "Insere todas as colunas graváveis (sem identity/computadas).",
                });

            foreach (var c in s.Columns)
                items.Add(new SqlCompletionItem(c.Key, IdentifierHelper.Quote(c.Key), SqlCompletionKind.Column, PColumn + (c.Value?.Ordinal ?? 0) / 1000)
                {
                    Suffix = c.Value?.DataType,
                    Description = c.Key + (c.Value != null ? "  " + c.Value.Describe() : ""),
                });
        }

        private void AddQualifiedMembers(List<SqlCompletionItem> items, List<string> qualifier, Ctx ctx, List<TableReference> scope,
            SqlStatement stmt, BatchAnalysis ba, IMetadataProvider md, string prefix)
        {
            var db = md.GetDatabase(null);
            var dbNames = md.GetDatabaseNames();
            bool IsDb(string n) => dbNames.Any(d => string.Equals(d, n, StringComparison.OrdinalIgnoreCase));

            // "alias.*" só é válido na lista do SELECT (não em WHERE, ON, GROUP BY, ORDER BY...)
            bool starAllowed = ctx.Clause == "SELECT" || ctx.Clause == "DISTINCT" || ctx.Clause == "TOP";

            void AddColumnsOf(ResolvedSource src, string exposedForStar)
            {
                if (src.Columns.Count > 0 && exposedForStar != null && starAllowed)
                {
                    var list = string.Join(", " + IdentifierHelper.Quote(exposedForStar) + ".", src.Columns.Select(c => IdentifierHelper.Quote(c.Key)));
                    items.Add(new SqlCompletionItem("* (todas as colunas)", list, SqlCompletionKind.Column, PStar)
                    {
                        FilterText = "*",
                        Description = "Insere todas as colunas de " + exposedForStar,
                    });
                }
                foreach (var c in src.Columns)
                    items.Add(new SqlCompletionItem(c.Key, IdentifierHelper.Quote(c.Key), SqlCompletionKind.Column, PColumn)
                    {
                        Suffix = c.Value?.DataType,
                        Description = c.Key + (c.Value != null ? "  " + c.Value.Describe() : "") + (src.Description != null ? "\n" + src.Description : ""),
                    });
            }

            void AddSchemaObjects(DatabaseMetadata d, string schema)
            {
                if (d == null) return;
                foreach (var o in d.ObjectsInSchema(schema))
                {
                    if (ctx.Kind == CompletionContextKind.Procedure && o.Type != DbObjectType.Procedure) continue;
                    if (ctx.Kind == CompletionContextKind.TableSource && !MatchesFilter(o, ctx.ObjectFilter)) continue;
                    if (ctx.Kind != CompletionContextKind.Procedure && ctx.Kind != CompletionContextKind.TableSource &&
                        ctx.Kind != CompletionContextKind.NewName && o.Type == DbObjectType.Procedure) continue;

                    SqlCompletionKind kind;
                    switch (o.Type)
                    {
                        case DbObjectType.Table: kind = SqlCompletionKind.Table; break;
                        case DbObjectType.View: kind = SqlCompletionKind.View; break;
                        case DbObjectType.Procedure: kind = SqlCompletionKind.Procedure; break;
                        case DbObjectType.TableFunction: kind = SqlCompletionKind.TableFunction; break;
                        case DbObjectType.Synonym: kind = SqlCompletionKind.Synonym; break;
                        default: kind = SqlCompletionKind.ScalarFunction; break;
                    }
                    string insert = IdentifierHelper.Quote(o.Name);
                    bool alias = _options.AutoAlias && ctx.Kind == CompletionContextKind.TableSource &&
                                 (ctx.Clause == "FROM" || ctx.Clause == "JOIN" || ctx.Clause == "APPLY") && ctx.ObjectFilter == null;
                    if (alias && (o.Type == DbObjectType.Table || o.Type == DbObjectType.View || o.Type == DbObjectType.Synonym))
                        insert += " " + IdentifierHelper.GenerateAlias(o.Name, scope.Select(r => r.ExposedName).Where(n => n != null).ToList());
                    if (o.Type == DbObjectType.TableFunction && ctx.Kind == CompletionContextKind.TableSource)
                        insert += "(" + SnippetCatalog.CaretMarker + ")";

                    items.Add(new SqlCompletionItem(o.Name, insert, kind, o.Type == DbObjectType.Table ? PTable : PView)
                    {
                        Suffix = o.TypeDescription,
                        Description = DescribeObject(o, o.HasColumns && !o.IsSystem ? md.GetColumns(d, o) : null),
                        IsSystemObject = o.IsSystem,
                    });
                }
            }

            void AddSchemasOf(DatabaseMetadata d)
            {
                if (d == null) return;
                foreach (var s in d.Schemas)
                    items.Add(new SqlCompletionItem(s, IdentifierHelper.Quote(s), SqlCompletionKind.Schema, PSchema - 8) { Description = "schema " + s + " em " + d.DatabaseName });
            }

            if (qualifier.Count == 1)
            {
                string q = qualifier[0];

                // 1) alias / tabela da instrução atual; 2) de outras instruções do lote (a mais próxima antes)
                var r = scope.FirstOrDefault(x => string.Equals(x.ExposedName, q, StringComparison.OrdinalIgnoreCase))
                        ?? ba.Statements.Where(s => s != stmt).SelectMany(s => s.Tables)
                              .Where(x => string.Equals(x.ExposedName, q, StringComparison.OrdinalIgnoreCase))
                              .OrderByDescending(x => x.Position).FirstOrDefault();
                if (r != null)
                {
                    AddColumnsOf(Resolve(r, md, ba), r.ExposedName);
                    return;
                }

                var cte = stmt?.Ctes.FirstOrDefault(c => string.Equals(c.Name, q, StringComparison.OrdinalIgnoreCase));
                if (cte != null)
                {
                    AddColumnsOf(Resolve(new TableReference { Kind = TableRefKind.Cte, NameParts = { cte.Name }, KnownColumns = cte.Columns }, md, ba), cte.Name);
                    return;
                }

                bool any = false;
                if (db != null && db.HasSchema(q))
                {
                    AddSchemaObjects(db, q);
                    any = true;
                }
                if (IsDb(q))
                {
                    AddSchemasOf(md.GetDatabase(q));
                    any = true;
                }
                if (any) return;

                if (q.StartsWith("#", StringComparison.Ordinal) || q.StartsWith("@", StringComparison.Ordinal))
                {
                    var lr = new TableReference { Kind = q.StartsWith("#") ? TableRefKind.TempTable : TableRefKind.TableVariable, NameParts = { q } };
                    AddColumnsOf(Resolve(lr, md, ba), q);
                    return;
                }

                // nome de tabela sem alias (ex.: Customers.Name)
                var obj = db?.FindObject(null, q);
                if (obj != null && obj.HasColumns)
                    AddColumnsOf(Resolve(new TableReference { NameParts = { q } }, md, ba), q);
                return;
            }

            if (qualifier.Count == 2)
            {
                string a = qualifier[0], b = qualifier[1];
                if (IsDb(a))
                {
                    var other = md.GetDatabase(a);
                    if (other != null)
                    {
                        AddSchemaObjects(other, string.IsNullOrEmpty(b) ? other.DefaultSchema : b);
                        return;
                    }
                }
                if (db != null && db.HasSchema(a))
                {
                    AddColumnsOf(Resolve(new TableReference { NameParts = { a, b } }, md, ba), null);
                }
                return;
            }

            if (qualifier.Count >= 3)
            {
                var r = new TableReference { NameParts = qualifier.Skip(qualifier.Count - 3).ToList() };
                AddColumnsOf(Resolve(r, md, ba), null);
            }
        }

        private static readonly string[] KeySuffixes = { "id", "cod", "codigo", "code", "key", "_id" };

        private static void AddJoinConditions(List<SqlCompletionItem> items, List<TableReference> scope, int prevIdx, BatchAnalysis ba, IMetadataProvider md)
        {
            // tabela do JOIN atual = última referência antes do ON
            var candidates = scope.Where(r => !r.IsInsertTarget && r.TokenIndex < prevIdx).OrderBy(r => r.TokenIndex).ToList();
            if (candidates.Count < 2) return;
            var right = candidates[candidates.Count - 1];
            var rightRes = Resolve(right, md, ba);
            if (rightRes.Columns.Count == 0) return;

            string Q(string alias, string col) => IdentifierHelper.Quote(alias) + "." + IdentifierHelper.Quote(col);
            int order = 0;

            foreach (var left in candidates.Take(candidates.Count - 1).Reverse())
            {
                var leftRes = Resolve(left, md, ba);
                if (leftRes.Columns.Count == 0) continue;
                bool foundFk = false;

                if (rightRes.Object != null && leftRes.Object != null && rightRes.Db != null && ReferenceEquals(rightRes.Db, leftRes.Db))
                {
                    foreach (var fk in rightRes.Db.ForeignKeysBetween(rightRes.Object.ObjectId, leftRes.Object.ObjectId))
                    {
                        if (fk.ColumnPairs.Count == 0) continue;
                        bool rightIsParent = fk.ParentObjectId == rightRes.Object.ObjectId;
                        var conds = fk.ColumnPairs.Select(p => rightIsParent
                            ? Q(right.ExposedName, p.Key) + " = " + Q(left.ExposedName, p.Value)
                            : Q(right.ExposedName, p.Value) + " = " + Q(left.ExposedName, p.Key));
                        var text = string.Join(" AND ", conds);
                        items.Add(new SqlCompletionItem(text, text, SqlCompletionKind.JoinCondition, PJoin + order++)
                        {
                            Description = "Condição de JOIN pela chave estrangeira " + fk.Name,
                        });
                        foundFk = true;
                    }
                }
                if (foundFk) continue;

                // heurística por nome: mesma coluna-chave nas duas tabelas, ou Id <-> {Tabela}Id
                // colunas podem repetir (subconsulta "SELECT a.Id, b.Id", collation case-sensitive): fica a primeira
                var leftCols = new Dictionary<string, ColumnInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in leftRes.Columns)
                    if (!leftCols.ContainsKey(c.Key)) leftCols[c.Key] = c.Value;
                foreach (var rc in rightRes.Columns)
                {
                    if (!leftCols.TryGetValue(rc.Key, out var lc)) continue;
                    bool keyLike = KeySuffixes.Any(s => rc.Key.EndsWith(s, StringComparison.OrdinalIgnoreCase)) ||
                                   (rc.Value?.IsPrimaryKey ?? false) || (lc?.IsPrimaryKey ?? false);
                    if (!keyLike) continue;
                    var text = Q(right.ExposedName, rc.Key) + " = " + Q(left.ExposedName, rc.Key);
                    items.Add(new SqlCompletionItem(text, text, SqlCompletionKind.JoinCondition, PJoin + 5 + order++)
                    { Description = "Condição de JOIN por nome de coluna" });
                }
                foreach (var pair in new[] { (pk: rightRes, pkRef: right, fk: leftRes, fkRef: left), (pk: leftRes, pkRef: left, fk: rightRes, fkRef: right) })
                {
                    var pkName = pair.pkRef.ObjectName;
                    if (string.IsNullOrEmpty(pkName) || pair.pk.Columns.All(c => !string.Equals(c.Key, "Id", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var singular = pkName.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? pkName.Substring(0, pkName.Length - 1) : pkName;
                    foreach (var cand in new[] { pkName + "Id", singular + "Id", pkName + "_Id", singular + "_Id" }.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var col = pair.fk.Columns.FirstOrDefault(c => string.Equals(c.Key, cand, StringComparison.OrdinalIgnoreCase));
                        if (col.Key == null) continue;
                        var text = pair.pkRef == right
                            ? Q(right.ExposedName, "Id") + " = " + Q(left.ExposedName, col.Key)
                            : Q(right.ExposedName, col.Key) + " = " + Q(left.ExposedName, "Id");
                        items.Add(new SqlCompletionItem(text, text, SqlCompletionKind.JoinCondition, PJoin + 5 + order++)
                        { Description = "Condição de JOIN por convenção de nomes" });
                        break;
                    }
                }
            }
        }

        private static void ApplyBracketStyle(List<SqlCompletionItem> items)
        {
            foreach (var it in items)
            {
                switch (it.Kind)
                {
                    case SqlCompletionKind.Column:
                    case SqlCompletionKind.Table:
                    case SqlCompletionKind.View:
                    case SqlCompletionKind.Schema:
                    case SqlCompletionKind.Database:
                    case SqlCompletionKind.Alias:
                    case SqlCompletionKind.Procedure:
                    case SqlCompletionKind.Synonym:
                        if (it.InsertText.StartsWith("[", StringComparison.Ordinal))
                            break;
                        if (it.InsertText.IndexOfAny(new[] { '.', ' ', ',' }) < 0)
                            it.InsertText = IdentifierHelper.Bracket(it.InsertText);
                        else if (it.InsertText.StartsWith(it.DisplayText + " ", StringComparison.Ordinal))
                            it.InsertText = IdentifierHelper.Bracket(it.DisplayText) + it.InsertText.Substring(it.DisplayText.Length); // "Tabela alias"
                        break;
                }
            }
        }

        private static void Deduplicate(List<SqlCompletionItem> items)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            items.RemoveAll(i => !seen.Add(i.Kind + "|" + i.DisplayText + "|" + i.InsertText + "|" + i.Suffix));
        }

        #endregion
    }
}
