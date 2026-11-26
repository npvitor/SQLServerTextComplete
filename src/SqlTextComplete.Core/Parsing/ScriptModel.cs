using System;
using System.Collections.Generic;
using System.Linq;

namespace SqlTextComplete.Core.Parsing
{
    public enum TableRefKind
    {
        Object,          // tabela/view/sinônimo/função do banco
        Derived,         // (SELECT ...) AS x
        Cte,
        TempTable,       // #t
        TableVariable,   // @t
    }

    public sealed class TableReference
    {
        public TableRefKind Kind { get; set; }

        /// <summary>Partes do nome: [db, schema, nome] / [schema, nome] / [nome].</summary>
        public List<string> NameParts { get; set; } = new List<string>();

        public string Alias { get; set; }

        /// <summary>Índice do primeiro token (na lista de tokens do lote).</summary>
        public int TokenIndex { get; set; }

        /// <summary>Posição no texto do primeiro token.</summary>
        public int Position { get; set; }

        /// <summary>Posição do token do alias (ou -1).</summary>
        public int AliasPosition { get; set; } = -1;

        /// <summary>Palavra-chave que introduziu a referência (FROM, JOIN, INTO...).</summary>
        public string IntroducedBy { get; set; }

        /// <summary>Alvo de INSERT / SELECT INTO: não entra no escopo de colunas da expressão.</summary>
        public bool IsInsertTarget { get; set; }

        public bool IsFunctionCall { get; set; }

        /// <summary>Colunas conhecidas para derivadas/CTE/temp (null = desconhecido).</summary>
        public List<string> KnownColumns { get; set; }

        public string ObjectName => NameParts.Count > 0 ? NameParts[NameParts.Count - 1] : null;

        public string SchemaName => NameParts.Count >= 2 ? NameParts[NameParts.Count - 2] : null;

        public string DatabaseName => NameParts.Count >= 3 ? NameParts[NameParts.Count - 3] : null;

        /// <summary>Nome pelo qual as colunas são referenciadas (alias ou nome do objeto).</summary>
        public string ExposedName => !string.IsNullOrEmpty(Alias) ? Alias : ObjectName;

        public override string ToString() => string.Join(".", NameParts) + (Alias != null ? " " + Alias : "");
    }

    public sealed class CteDefinition
    {
        public string Name { get; set; }
        public List<string> Columns { get; set; } = new List<string>();
        public int Position { get; set; }
    }

    public sealed class LocalTableDefinition
    {
        public string Name { get; set; }       // #temp ou @tabela
        public List<string> Columns { get; set; } = new List<string>();
        public int Position { get; set; }
    }

    public sealed class VariableDeclaration
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public int Position { get; set; }
    }

    public sealed class SqlStatement
    {
        public int StartIndex { get; set; }
        public int EndIndex { get; set; }   // exclusivo
        public string FirstKeyword { get; set; }
        public List<TableReference> Tables { get; } = new List<TableReference>();
        public List<CteDefinition> Ctes { get; } = new List<CteDefinition>();

        internal bool HasSelect;
        internal bool HasValues;
        internal bool MainQuerySeen;

        public bool ContainsTokenIndex(int index) => index >= StartIndex && index < EndIndex;
    }

    public sealed class BatchAnalysis
    {
        public string Text { get; set; }
        public int BatchStart { get; set; }
        public int BatchEnd { get; set; }

        /// <summary>Tokens significativos do lote (sem comentários).</summary>
        public List<SqlToken> Tokens { get; set; } = new List<SqlToken>();

        public List<SqlStatement> Statements { get; } = new List<SqlStatement>();
        public Dictionary<string, VariableDeclaration> Variables { get; } = new Dictionary<string, VariableDeclaration>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, LocalTableDefinition> TableVariables { get; } = new Dictionary<string, LocalTableDefinition>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tabelas temporárias definidas em todo o documento (persistem entre lotes).</summary>
        public Dictionary<string, LocalTableDefinition> TempTables { get; } = new Dictionary<string, LocalTableDefinition>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Índice do último token que termina antes (ou em) <paramref name="position"/>; -1 se nenhum.</summary>
        public int LastTokenIndexBefore(int position)
        {
            int lo = 0, hi = Tokens.Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Tokens[mid].End <= position) { ans = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return ans;
        }

        public SqlStatement StatementContaining(int tokenIndex) =>
            Statements.FirstOrDefault(s => s.ContainsTokenIndex(tokenIndex));
    }
}
