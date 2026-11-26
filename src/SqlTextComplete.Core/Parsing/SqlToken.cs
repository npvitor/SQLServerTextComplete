using System;

namespace SqlTextComplete.Core.Parsing
{
    public enum SqlTokenKind
    {
        Identifier,        // palavras: SELECT, Customers, #temp, $action
        QuotedIdentifier,  // [Nome] ou "Nome"
        Variable,          // @x, @@ROWCOUNT
        String,            // 'abc', N'abc'
        Number,
        Comment,
        Dot,
        Comma,
        OpenParen,
        CloseParen,
        Semicolon,
        Operator,
    }

    public sealed class SqlToken
    {
        public SqlToken(SqlTokenKind kind, int start, string text, bool unterminated = false)
        {
            Kind = kind;
            Start = start;
            Text = text;
            Unterminated = unterminated;
        }

        public SqlTokenKind Kind { get; }
        public int Start { get; }
        public string Text { get; }
        public int Length => Text.Length;
        public int End => Start + Text.Length;

        /// <summary>String/identificador/comentário sem fechamento (ex.: o usuário ainda está digitando).</summary>
        public bool Unterminated { get; }

        public bool IsNameLike => Kind == SqlTokenKind.Identifier || Kind == SqlTokenKind.QuotedIdentifier;

        /// <summary>Valor do identificador sem colchetes/aspas.</summary>
        public string Value
        {
            get
            {
                if (Kind != SqlTokenKind.QuotedIdentifier)
                    return Text;
                if (Text.Length == 0)
                    return Text;
                char open = Text[0];
                char close = open == '[' ? ']' : '"';
                string inner = Text.Substring(1);
                if (!Unterminated && inner.Length > 0 && inner[inner.Length - 1] == close)
                    inner = inner.Substring(0, inner.Length - 1);
                return inner.Replace(new string(close, 2), new string(close, 1));
            }
        }

        public bool Is(string keyword) =>
            Kind == SqlTokenKind.Identifier && string.Equals(Text, keyword, StringComparison.OrdinalIgnoreCase);

        public bool IsAny(params string[] keywords)
        {
            if (Kind != SqlTokenKind.Identifier)
                return false;
            foreach (var k in keywords)
                if (string.Equals(Text, k, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        public override string ToString() => $"{Kind}:{Text}@{Start}";
    }
}
