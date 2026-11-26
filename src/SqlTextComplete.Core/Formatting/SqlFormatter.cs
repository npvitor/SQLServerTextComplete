using System;
using System.Collections.Generic;
using System.Text;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Parsing;

namespace SqlTextComplete.Core.Formatting
{
    public sealed class FormatOptions
    {
        public int IndentSize { get; set; } = 4;
        public bool UseTabs { get; set; } = false;
        public KeywordCase KeywordCase { get; set; } = KeywordCase.Upper;

        /// <summary>Uma coluna por linha na lista do SELECT.</summary>
        public bool SelectColumnsOnNewLines { get; set; } = true;

        /// <summary>AND/OR em linha nova no WHERE/ON/HAVING.</summary>
        public bool LogicalOperatorsOnNewLines { get; set; } = true;
    }

    /// <summary>
    /// Formatador T-SQL enxuto, baseado em tokens: quebra cláusulas, indenta subconsultas e blocos BEGIN/END,
    /// padroniza a caixa das palavras-chave e o espaçamento. Strings e comentários são preservados byte a byte.
    /// </summary>
    public sealed class SqlFormatter
    {
        private sealed class Frame
        {
            public bool IsSubquery;
            public bool IsColumnList;
            public int Base;
            public string Clause;
            public bool SelectPending;
            public bool BetweenPending;
        }

        private readonly FormatOptions _o;
        private StringBuilder _sb;
        private string _nl;
        private bool _lineStart;
        private int _lineIndent;
        private bool _forceNewLine;
        private bool _noSpaceNext;
        private int _blockIndent;
        private int _caseDepth;
        private List<Frame> _frames;

        public SqlFormatter(FormatOptions options = null)
        {
            _o = options ?? new FormatOptions();
        }

        public string Format(string text) => Format(text, 0);

        /// <param name="baseIndent">Nível de indentação inicial (ao formatar uma seleção).</param>
        public string Format(string text, int baseIndent)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            _nl = text.Contains("\r\n") ? "\r\n" : "\n";
            _sb = new StringBuilder(text.Length + text.Length / 4);
            _lineStart = true;
            _lineIndent = baseIndent;
            _forceNewLine = false;
            _noSpaceNext = false;
            _blockIndent = baseIndent;
            _caseDepth = 0;
            _lineCommentAt = -1;
            _frames = new List<Frame> { new Frame { Base = baseIndent } };

            var toks = SqlTokenizer.Tokenize(text);
            for (int i = 0; i < toks.Count; i++)
                Emit(text, toks, i);

            var result = _sb.ToString().TrimEnd();
            return text.EndsWith("\n", StringComparison.Ordinal) ? result + _nl : result;
        }

        /// <summary>
        /// Garantia de segurança: o texto formatado deve ter exatamente os mesmos tokens do original
        /// (só espaços/quebras de linha e a caixa de palavras-chave podem mudar).
        /// </summary>
        public static bool IsEquivalent(string original, string formatted)
        {
            var a = SqlTokenizer.Tokenize(original ?? "");
            var b = SqlTokenizer.Tokenize(formatted ?? "");
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Kind != b[i].Kind)
                    return false;
                // só a caixa de palavras-chave pode mudar; identificadores do usuário são comparados byte a byte
                var cmp = CanChangeCase(a, i) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var ta = a[i].Kind == SqlTokenKind.Comment ? a[i].Text.TrimEnd() : a[i].Text;
                var tb = b[i].Kind == SqlTokenKind.Comment ? b[i].Text.TrimEnd() : b[i].Text;
                if (!string.Equals(ta, tb, cmp))
                    return false;
            }
            return true;
        }

        private Frame Top => _frames[_frames.Count - 1];
        private bool InRoot => _frames.Count == 1;

        private static SqlToken Prev(List<SqlToken> toks, int i)
        {
            for (int k = i - 1; k >= 0; k--)
                if (toks[k].Kind != SqlTokenKind.Comment) return toks[k];
            return null;
        }

        private static SqlToken Next(List<SqlToken> toks, int i, int skip = 0)
        {
            for (int k = i + 1; k < toks.Count; k++)
            {
                if (toks[k].Kind == SqlTokenKind.Comment) continue;
                if (skip-- == 0) return toks[k];
            }
            return null;
        }

        private static int NewLinesBetween(string text, int from, int to)
        {
            int n = 0;
            for (int k = Math.Max(0, from); k < to && k < text.Length; k++)
                if (text[k] == '\n') n++;
            return n;
        }

        private string Indent(int level) =>
            level <= 0 ? "" : (_o.UseTabs ? new string('\t', level) : new string(' ', level * _o.IndentSize));

        private void NewLine(int level, bool blank)
        {
            int len = _sb.Length;
            while (len > 0 && (_sb[len - 1] == ' ' || _sb[len - 1] == '\t')) len--;
            _sb.Length = len;
            if (_sb.Length > 0 && !_lineStart)
            {
                _sb.Append(_nl);
                if (blank) _sb.Append(_nl);
            }
            else if (_sb.Length > 0 && blank && !EndsWithBlankLine())
            {
                _sb.Append(_nl);
            }
            _lineStart = true;
            _lineIndent = Math.Max(0, level);
            _lineCommentAt = -1;
        }

        private int _lineCommentAt = -1;

        /// <summary>A linha atual do resultado termina num comentário de linha?</summary>
        private bool EndsWithLineComment() => _lineCommentAt >= 0 && _lineCommentAt < _sb.Length && _sb.ToString(_lineCommentAt, 2) == "--";

        private bool EndsWithBlankLine()
        {
            var s = _sb.ToString();
            return s.EndsWith(_nl + _nl, StringComparison.Ordinal);
        }

        /// <summary>
        /// A caixa deste token pode ser trocada? Só palavras reservadas / da lista segura, ou função interna colada a "(",
        /// e nunca quando faz parte de um nome com ponto (x.Type, dbo.Level). Regra única usada também por <see cref="IsEquivalent"/>.
        /// </summary>
        internal static bool CanChangeCase(List<SqlToken> toks, int i)
        {
            var t = toks[i];
            if (t.Kind != SqlTokenKind.Identifier)
                return false;
            var prev = Prev(toks, i);
            var next = Next(toks, i);
            if ((prev != null && prev.Kind == SqlTokenKind.Dot) || (next != null && next.Kind == SqlTokenKind.Dot))
                return false;
            if (SqlKeywords.IsCaseInsensitiveKeyword(t.Text))
                return true;
            return next != null && next.Kind == SqlTokenKind.OpenParen && next.Start == t.End && SqlKeywords.FindFunction(t.Text) != null;
        }

        private string Cased(string s) => IdentifierHelper.ApplyKeywordCase(s, _o.KeywordCase, s);

        private int CurrentBase(Frame f, bool continuation)
        {
            int b = ReferenceEquals(f, _frames[0]) ? _blockIndent : f.Base;
            return continuation ? b + 1 : b;
        }

        private void Emit(string text, List<SqlToken> toks, int i)
        {
            var t = toks[i];
            var prev = Prev(toks, i);
            var next = Next(toks, i);
            var raw = i > 0 ? toks[i - 1] : null;
            int gapNewLines = raw != null ? NewLinesBetween(text, raw.End, t.Start) : 0;
            var f = Top;

            // ---------- comentários: preservados ----------
            if (t.Kind == SqlTokenKind.Comment)
            {
                if (_forceNewLine || (gapNewLines > 0 && _sb.Length > 0))
                {
                    NewLine(_lineStart ? _lineIndent : CurrentBase(f, f.Clause != null && f.Clause != "BLOCK"), gapNewLines > 1);
                    _forceNewLine = false;
                }
                Write(t.Text, space: !_lineStart);
                if (t.Text.StartsWith("--", StringComparison.Ordinal))
                    _lineCommentAt = _sb.Length - t.Text.Length;
                int nextStart = i + 1 < toks.Count ? toks[i + 1].Start : text.Length;
                if (t.Text.StartsWith("--", StringComparison.Ordinal) || NewLinesBetween(text, t.End, nextStart) > 0)
                    _forceNewLine = true;
                return;
            }

            string upper = t.Kind == SqlTokenKind.Identifier ? t.Text.ToUpperInvariant() : null;
            string outText = t.Text;
            if (CanChangeCase(toks, i))
                outText = Cased(t.Text);

            // ---------- GO ----------
            if (upper == "GO" && IsAloneOnLine(text, t))
            {
                NewLine(0, _sb.Length > 0);
                Write(outText, false);
                _forceNewLine = true;
                _frames.RemoveRange(1, _frames.Count - 1);
                _frames[0].Clause = null;
                _blockIndent = 0;
                _caseDepth = 0;
                return;
            }

            // ---------- fecha parêntese ----------
            if (t.Kind == SqlTokenKind.CloseParen)
            {
                if (_frames.Count > 1)
                {
                    var closing = Top;
                    _frames.RemoveAt(_frames.Count - 1);
                    if (closing.IsSubquery || closing.IsColumnList)
                    {
                        NewLine(closing.Base - 1, false);
                        _forceNewLine = false;
                    }
                }
                if (_forceNewLine)
                {
                    // ex.: "0 -- comentário" seguido de ")": o ")" não pode cair dentro do comentário
                    NewLine(CurrentBase(Top, continuation: false), false);
                    _forceNewLine = false;
                }
                WriteWithSpacing(toks, i, outText, prev);
                return;
            }

            // ---------- quebra de linha ----------
            int? level = null;
            bool blank = false;

            if (upper != null)
            {
                if (upper == "CASE") _caseDepth++;

                if (prev == null)
                {
                    UpdateClause(upper, f); // primeiro token: sem quebra, mas define a cláusula
                }
                else if (IsClauseBreak(toks, i, prev, next, f))
                {
                    if ((upper == "END") && InRoot)
                        _blockIndent = Math.Max(0, _blockIndent - 1);
                    level = CurrentBase(f, continuation: false);
                    blank = gapNewLines > 1 && InRoot;
                    UpdateClause(upper, f);
                }
                else if (upper == "END" && _caseDepth > 0)
                {
                    _caseDepth--;
                }
                else if ((upper == "AND" || upper == "OR") && _o.LogicalOperatorsOnNewLines && _caseDepth == 0 &&
                         (f.Clause == "WHERE" || f.Clause == "ON" || f.Clause == "HAVING"))
                {
                    if (upper == "AND" && f.BetweenPending)
                        f.BetweenPending = false;
                    else
                        level = CurrentBase(f, continuation: true);
                }

                if (upper == "BETWEEN") f.BetweenPending = true;
            }

            // primeira coluna depois de SELECT [DISTINCT] [TOP n]
            if (level == null && f.SelectPending && upper != "SELECT")
            {
                bool modifier = t.IsAny("DISTINCT", "ALL", "TOP", "PERCENT", "TIES") ||
                                (t.Is("WITH") && next != null && next.Is("TIES")) ||
                                (prev != null && prev.Is("TOP") &&
                                 (t.Kind == SqlTokenKind.Number || t.Kind == SqlTokenKind.OpenParen || t.Kind == SqlTokenKind.Variable));
                if (!modifier)
                {
                    f.SelectPending = false;
                    if (_o.SelectColumnsOnNewLines)
                        level = CurrentBase(f, continuation: true);
                }
            }

            if (level == null && _forceNewLine)
                level = CurrentBase(f, continuation: f.Clause != null && f.Clause != "BLOCK");

            if (level == null && f.IsColumnList && prev != null && (prev.Kind == SqlTokenKind.Comma || prev.Kind == SqlTokenKind.OpenParen))
                level = f.Base;

            if (level != null)
            {
                NewLine(level.Value, blank);
                _forceNewLine = false;
            }

            WriteWithSpacing(toks, i, outText, prev);

            // ---------- efeitos posteriores ----------
            if (t.Kind == SqlTokenKind.OpenParen)
            {
                var n1 = Next(toks, i, 1);
                bool sub = next != null && (next.Is("SELECT") || (next.Is("WITH") && n1 != null && n1.IsNameLike));
                bool cols = !sub && IsColumnDefinitionList(toks, i);
                _frames.Add(new Frame
                {
                    IsSubquery = sub,
                    IsColumnList = cols,
                    Base = sub || cols ? _lineIndent + 1 : f.Base,
                });
                return;
            }

            if (t.Kind == SqlTokenKind.Semicolon)
            {
                _forceNewLine = true;
                if (InRoot) f.Clause = null;
                return;
            }

            if (t.Kind == SqlTokenKind.Comma)
            {
                if (_caseDepth == 0 && ((f.Clause == "SELECT" && _o.SelectColumnsOnNewLines) || f.Clause == "SET" ||
                                        f.Clause == "FROM" || f.Clause == "DECLARE"))
                    _forceNewLine = true;
                return;
            }

            if (upper == "BEGIN" && InRoot && (next == null || !next.IsAny("TRAN", "TRANSACTION", "DISTRIBUTED", "DIALOG", "CONVERSATION")))
            {
                if (next != null && next.IsAny("TRY", "CATCH"))
                    return; // TRY/CATCH aplica a indentação
                _blockIndent++;
                f.Clause = "BLOCK";
                _forceNewLine = true;
                return;
            }

            if ((upper == "TRY" || upper == "CATCH") && prev != null && prev.Is("BEGIN") && InRoot)
            {
                _blockIndent++;
                f.Clause = "BLOCK";
                _forceNewLine = true;
                return;
            }

            if (upper == "AS" && InRoot && IsRoutineBodyAs(toks, i))
            {
                _forceNewLine = true;
                f.Clause = null;
            }
        }

        private static bool IsAloneOnLine(string text, SqlToken t)
        {
            int k = t.Start - 1;
            while (k >= 0 && (text[k] == ' ' || text[k] == '\t')) k--;
            if (k >= 0 && text[k] != '\n') return false;
            k = t.End;
            while (k < text.Length && text[k] != '\n')
            {
                if (!char.IsWhiteSpace(text[k]) && !char.IsDigit(text[k])) return false;
                k++;
            }
            return true;
        }

        private static bool IsRoutineBodyAs(List<SqlToken> toks, int i)
        {
            // AS de CREATE/ALTER PROCEDURE/FUNCTION/VIEW/TRIGGER (não "AS alias")
            for (int k = i - 1; k >= 0 && k > i - 400; k--)
            {
                var t = toks[k];
                if (t.Kind == SqlTokenKind.Semicolon) return false;
                if (t.IsAny("SELECT", "FROM", "JOIN", "CAST", "CONVERT", "AS", "DECLARE")) return false;
                if (t.IsAny("PROCEDURE", "PROC", "FUNCTION", "VIEW", "TRIGGER") && k > 0 && toks[k - 1].IsAny("CREATE", "ALTER"))
                    return true;
            }
            return false;
        }

        private static bool IsColumnDefinitionList(List<SqlToken> toks, int openIdx)
        {
            // CREATE TABLE nome (   /   DECLARE @t TABLE (
            int k = openIdx - 1;
            if (k >= 1 && toks[k].Is("TABLE") && toks[k - 1].Kind == SqlTokenKind.Variable)
                return true;
            while (k >= 0 && (toks[k].IsNameLike || toks[k].Kind == SqlTokenKind.Dot) && !toks[k].Is("TABLE")) k--;
            return k >= 1 && k < openIdx - 1 && toks[k].Is("TABLE") && toks[k - 1].Is("CREATE");
        }

        private bool IsClauseBreak(List<SqlToken> toks, int i, SqlToken prev, SqlToken next, Frame f)
        {
            if (prev == null || f.IsColumnList || !(f.IsSubquery || InRoot))
                return false;
            string u = toks[i].Text.ToUpperInvariant();
            if (_caseDepth > 0 && u != "CASE")
                return false;

            switch (u)
            {
                case "SELECT":
                    return !(prev.Kind == SqlTokenKind.OpenParen && !f.IsSubquery);
                case "FROM":
                    return !prev.IsAny("DELETE", "NEXT", "FIRST", "PRIOR", "LAST", "ABSOLUTE", "RELATIVE");
                case "WHERE":
                case "HAVING":
                case "VALUES":
                case "OPTION":
                case "UNION":
                case "EXCEPT":
                case "INTERSECT":
                case "OFFSET":
                case "OUTPUT":
                    return true;
                case "GROUP":
                case "ORDER":
                    return next != null && next.Is("BY");
                case "INTO":
                    return f.Clause == "SELECT";
                case "SET":
                    return !prev.IsAny("DELETE", "UPDATE");
                case "JOIN":
                    return !prev.IsAny("INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "LOOP", "HASH", "MERGE", "REMOTE");
                case "INNER":
                case "LEFT":
                case "RIGHT":
                case "FULL":
                case "CROSS":
                    return next != null && next.IsAny("JOIN", "OUTER", "APPLY", "LOOP", "HASH", "MERGE");
                case "OUTER":
                    return next != null && next.Is("APPLY") && !prev.IsAny("LEFT", "RIGHT", "FULL");
                case "INSERT":
                case "UPDATE":
                case "DELETE":
                case "MERGE":
                    return !(prev.Kind == SqlTokenKind.Comma ||
                             prev.IsAny("THEN", "ON", "FOR", "AFTER", "OF", "INSTEAD", "GRANT", "DENY", "REVOKE", "NOT"));
                case "WITH":
                {
                    var n1 = Next(toks, i, 1);
                    return next != null && next.IsNameLike && n1 != null && (n1.Is("AS") || n1.Kind == SqlTokenKind.OpenParen) &&
                           (prev.Kind == SqlTokenKind.Semicolon || prev.Kind == SqlTokenKind.CloseParen || prev.IsNameLike ||
                            prev.Kind == SqlTokenKind.Number || prev.Kind == SqlTokenKind.String);
                }
                case "EXEC":
                case "EXECUTE":
                    return !prev.IsAny("WITH", "GRANT", "DENY", "REVOKE") && prev.Kind != SqlTokenKind.Operator;
                case "IF":
                    return !prev.IsAny("TABLE", "VIEW", "PROCEDURE", "PROC", "FUNCTION", "INDEX", "TRIGGER", "SCHEMA",
                        "DATABASE", "TYPE", "COLUMN", "CONSTRAINT");
                case "CREATE":
                case "ALTER":
                case "DROP":
                    return !prev.Is("OR") && f.Clause != "ALTER";
                case "END":
                case "ELSE":
                    return _caseDepth == 0;
                case "FETCH":
                    return !prev.IsAny("ROWS", "ROW");
                case "BEGIN":
                case "DECLARE":
                case "WHILE":
                case "PRINT":
                case "RETURN":
                case "RAISERROR":
                case "THROW":
                case "USE":
                case "TRUNCATE":
                case "COMMIT":
                case "ROLLBACK":
                case "OPEN":
                case "CLOSE":
                case "DEALLOCATE":
                case "WAITFOR":
                case "BREAK":
                case "CONTINUE":
                case "GOTO":
                    return true;
                default:
                    return false;
            }
        }

        private static void UpdateClause(string u, Frame f)
        {
            switch (u)
            {
                case "SELECT":
                    f.Clause = "SELECT";
                    f.SelectPending = true;
                    break;
                case "INNER":
                case "LEFT":
                case "RIGHT":
                case "FULL":
                case "CROSS":
                case "OUTER":
                case "JOIN":
                    f.Clause = "ON";
                    break;
                case "GROUP":
                case "ORDER":
                    f.Clause = "BY";
                    break;
                case "BEGIN":
                case "END":
                    f.Clause = "BLOCK";
                    break;
                default:
                    f.Clause = u;
                    break;
            }
            f.BetweenPending = false;
        }

        private void WriteWithSpacing(List<SqlToken> toks, int i, string outText, SqlToken prev)
        {
            var t = toks[i];
            bool space;
            if (_lineStart || prev == null || _noSpaceNext)
                space = false;
            else if (t.Kind == SqlTokenKind.Comma || t.Kind == SqlTokenKind.Semicolon || t.Kind == SqlTokenKind.CloseParen || t.Kind == SqlTokenKind.Dot)
                space = false;
            else if (prev.Kind == SqlTokenKind.OpenParen || prev.Kind == SqlTokenKind.Dot)
                space = false;
            else if (t.Kind == SqlTokenKind.OpenParen)
                space = !((prev.IsNameLike || prev.Kind == SqlTokenKind.Variable) && t.Start == prev.End && !IsKeywordNeedingSpace(prev));
            else if (t.Text == "::" || prev.Text == "::")
                space = false;
            else
                space = true;

            _noSpaceNext = false;

            // sinal unário: "-1", "+x"
            if ((t.Text == "-" || t.Text == "+" || t.Text == "~") && t.Kind == SqlTokenKind.Operator &&
                (prev == null || prev.Kind == SqlTokenKind.Operator || prev.Kind == SqlTokenKind.OpenParen ||
                 prev.Kind == SqlTokenKind.Comma ||
                 (prev.Kind == SqlTokenKind.Identifier && SqlKeywords.Reserved.Contains(prev.Text) && !prev.Is("NULL"))))
                _noSpaceNext = true;

            Write(outText, space);
        }

        private static bool IsKeywordNeedingSpace(SqlToken t) =>
            t.Kind == SqlTokenKind.Identifier && t.IsAny("IN", "VALUES", "EXISTS", "AS", "ON", "AND", "OR", "NOT", "OVER",
                "TABLE", "FROM", "JOIN", "WHERE", "SELECT", "INTO", "WITH", "THEN", "ELSE", "WHEN", "RETURNS", "RETURN",
                "APPLY", "USING", "BY", "IS", "ALL", "ANY", "SOME", "KEY", "UNIQUE", "CHECK", "REFERENCES", "INCLUDE",
                "OPTION", "IF");

        private void Write(string s, bool space)
        {
            // rede de segurança: nada pode ser escrito na mesma linha depois de um comentário "--"
            if (!_lineStart && EndsWithLineComment())
                NewLine(_lineIndent, false);

            if (_lineStart)
            {
                _sb.Append(Indent(_lineIndent));
                _lineStart = false;
            }
            else if (space)
            {
                _sb.Append(' ');
            }
            _sb.Append(s);
        }
    }
}
