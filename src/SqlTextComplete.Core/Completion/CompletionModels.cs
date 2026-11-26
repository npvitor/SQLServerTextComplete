using System.Collections.Generic;

namespace SqlTextComplete.Core.Completion
{
    public enum SqlCompletionKind
    {
        Keyword,
        Function,          // função interna (GETDATE, COUNT...)
        DataType,
        Snippet,
        Database,
        Schema,
        Table,
        View,
        Procedure,
        ScalarFunction,    // função escalar do usuário
        TableFunction,     // função de tabela do usuário
        Synonym,
        Column,
        Alias,
        Variable,
        Parameter,
        JoinCondition,
        Cte,
        TempTable,
        TableVariable,
        SystemVariable,
        TableHint,
    }

    public enum KeywordCase
    {
        Upper,
        Lower,
        AsTyped,
    }

    public sealed class CompletionOptions
    {
        public KeywordCase KeywordCase { get; set; } = KeywordCase.Upper;

        /// <summary>Gera alias automaticamente ao inserir tabela em FROM/JOIN (ex.: Customers c).</summary>
        public bool AutoAlias { get; set; } = true;

        /// <summary>Sempre inserir schema (dbo.Tabela). Se falso, só quando necessário.</summary>
        public bool AlwaysQualifyWithSchema { get; set; } = false;

        /// <summary>Insere "GETDATE()" completo para funções sem argumentos.</summary>
        public bool CompleteParenthesesForNoArgFunctions { get; set; } = true;

        /// <summary>Snippets extras/override do usuário.</summary>
        public List<Catalog.SqlSnippet> ExtraSnippets { get; } = new List<Catalog.SqlSnippet>();

        public static CompletionOptions Default => new CompletionOptions();
    }

    public sealed class SqlCompletionItem
    {
        public SqlCompletionItem(string displayText, string insertText, SqlCompletionKind kind, int priority)
        {
            DisplayText = displayText;
            InsertText = insertText;
            FilterText = displayText;
            Kind = kind;
            Priority = priority;
        }

        /// <summary>Texto mostrado na lista.</summary>
        public string DisplayText { get; set; }

        /// <summary>Texto inserido. Pode conter <see cref="Catalog.SnippetCatalog.CaretMarker"/> e \n.</summary>
        public string InsertText { get; set; }

        /// <summary>Texto usado para filtrar contra o que o usuário digitou.</summary>
        public string FilterText { get; set; }

        /// <summary>Texto cinza à direita (tabela da coluna, tipo do objeto...).</summary>
        public string Suffix { get; set; }

        /// <summary>Tooltip.</summary>
        public string Description { get; set; }

        public SqlCompletionKind Kind { get; set; }

        /// <summary>Menor = aparece antes (entre itens com mesma qualidade de match).</summary>
        public int Priority { get; set; }

        public bool IsSystemObject { get; set; }

        public override string ToString() => $"{Kind}:{DisplayText} -> {InsertText}";
    }

    public enum CompletionContextKind
    {
        None,
        StatementStart,
        Expression,
        TableSource,
        AfterTableSource,     // FROM t |  (alias ou palavra-chave)
        AfterExpression,      // WHERE a = 1 |
        Procedure,
        ProcedureParameters,
        Database,
        DataType,
        QualifiedMember,      // x.|
        InsertColumns,        // INSERT INTO t (|
        Variable,
        TableHint,
        NewName,              // nome novo (alias, CREATE TABLE x...) => não sugerir
    }

    public sealed class CompletionResult
    {
        public static readonly CompletionResult Empty = new CompletionResult(0, 0, new List<SqlCompletionItem>(), CompletionContextKind.None);

        public CompletionResult(int replaceStart, int replaceLength, List<SqlCompletionItem> items, CompletionContextKind context)
        {
            ReplaceStart = replaceStart;
            ReplaceLength = replaceLength;
            Items = items;
            Context = context;
        }

        public int ReplaceStart { get; }
        public int ReplaceLength { get; }
        public List<SqlCompletionItem> Items { get; }
        public CompletionContextKind Context { get; }

        /// <summary>Modo sugestão: nada é pré-selecionado com força (o usuário provavelmente digita um nome novo).</summary>
        public bool SuggestionMode { get; set; }

        /// <summary>Texto já digitado (prefixo) no momento do pedido.</summary>
        public string Prefix { get; set; }

        /// <summary>Para diagnóstico.</summary>
        public string DebugInfo { get; set; }
    }
}
