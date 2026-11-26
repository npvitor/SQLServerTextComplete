using System.Collections.Immutable;
using Microsoft.VisualStudio.Core.Imaging;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text.Adornments;
using SqlTextComplete.Core.Completion;

namespace SqlTextComplete.Ssms.Completion
{
    /// <summary>Ícones do catálogo do próprio SSMS (KnownImageIds) e filtros da lista.</summary>
    internal static class CompletionIcons
    {
        private static ImageElement Img(int id, string name) => new ImageElement(new ImageId(KnownImageIds.ImageCatalogGuid, id), name);

        public static readonly ImageElement Table = Img(KnownImageIds.Table, "Tabela");
        public static readonly ImageElement View = Img(KnownImageIds.View, "View");
        public static readonly ImageElement Column = Img(KnownImageIds.Column, "Coluna");
        public static readonly ImageElement Procedure = Img(KnownImageIds.StoredProcedure, "Procedure");
        public static readonly ImageElement ScalarFunction = Img(KnownImageIds.ScalarFunction, "Função");
        public static readonly ImageElement TableFunction = Img(KnownImageIds.TableFunction, "Função de tabela");
        public static readonly ImageElement Database = Img(KnownImageIds.Database, "Banco");
        public static readonly ImageElement Schema = Img(KnownImageIds.Schema, "Schema");
        public static readonly ImageElement Keyword = Img(KnownImageIds.IntellisenseKeyword, "Palavra-chave");
        public static readonly ImageElement Snippet = Img(KnownImageIds.Snippet, "Snippet");
        public static readonly ImageElement Variable = Img(KnownImageIds.LocalVariable, "Variável");
        public static readonly ImageElement Parameter = Img(KnownImageIds.Parameter, "Parâmetro");
        public static readonly ImageElement Function = Img(KnownImageIds.Method, "Função");
        public static readonly ImageElement Type = Img(KnownImageIds.Type, "Tipo");
        public static readonly ImageElement Join = Img(KnownImageIds.Join, "JOIN");
        public static readonly ImageElement Synonym = Img(KnownImageIds.Synonym, "Sinônimo");
        public static readonly ImageElement Alias = Img(KnownImageIds.Reference, "Alias");
        public static readonly ImageElement Constant = Img(KnownImageIds.Constant, "Constante");

        public static readonly CompletionFilter ColumnsFilter = new CompletionFilter("Colunas", "C", Column);
        public static readonly CompletionFilter TablesFilter = new CompletionFilter("Tabelas", "T", Table);
        public static readonly CompletionFilter RoutinesFilter = new CompletionFilter("Rotinas", "R", Procedure);
        public static readonly CompletionFilter KeywordsFilter = new CompletionFilter("Palavras-chave", "K", Keyword);
        public static readonly CompletionFilter SnippetsFilter = new CompletionFilter("Snippets", "S", Snippet);

        public static readonly ImmutableArray<CompletionFilter> AllFilters =
            ImmutableArray.Create(ColumnsFilter, TablesFilter, RoutinesFilter, KeywordsFilter, SnippetsFilter);

        private static readonly ImmutableArray<CompletionFilter> Cols = ImmutableArray.Create(ColumnsFilter);
        private static readonly ImmutableArray<CompletionFilter> Tabs = ImmutableArray.Create(TablesFilter);
        private static readonly ImmutableArray<CompletionFilter> Routs = ImmutableArray.Create(RoutinesFilter);
        private static readonly ImmutableArray<CompletionFilter> Kws = ImmutableArray.Create(KeywordsFilter);
        private static readonly ImmutableArray<CompletionFilter> Snips = ImmutableArray.Create(SnippetsFilter);

        public static ImageElement IconFor(SqlCompletionKind kind)
        {
            switch (kind)
            {
                case SqlCompletionKind.Table:
                case SqlCompletionKind.Cte:
                case SqlCompletionKind.TempTable:
                case SqlCompletionKind.TableVariable: return Table;
                case SqlCompletionKind.View: return View;
                case SqlCompletionKind.Column: return Column;
                case SqlCompletionKind.Procedure: return Procedure;
                case SqlCompletionKind.ScalarFunction: return ScalarFunction;
                case SqlCompletionKind.TableFunction: return TableFunction;
                case SqlCompletionKind.Database: return Database;
                case SqlCompletionKind.Schema: return Schema;
                case SqlCompletionKind.Snippet: return Snippet;
                case SqlCompletionKind.Variable: return Variable;
                case SqlCompletionKind.SystemVariable: return Constant;
                case SqlCompletionKind.Parameter: return Parameter;
                case SqlCompletionKind.Function: return Function;
                case SqlCompletionKind.DataType: return Type;
                case SqlCompletionKind.JoinCondition: return Join;
                case SqlCompletionKind.Synonym: return Synonym;
                case SqlCompletionKind.Alias: return Alias;
                default: return Keyword;
            }
        }

        public static ImmutableArray<CompletionFilter> FiltersFor(SqlCompletionKind kind)
        {
            switch (kind)
            {
                case SqlCompletionKind.Column:
                case SqlCompletionKind.JoinCondition:
                    return Cols;
                case SqlCompletionKind.Table:
                case SqlCompletionKind.View:
                case SqlCompletionKind.Cte:
                case SqlCompletionKind.TempTable:
                case SqlCompletionKind.TableVariable:
                case SqlCompletionKind.Synonym:
                case SqlCompletionKind.Alias:
                case SqlCompletionKind.Schema:
                case SqlCompletionKind.Database:
                    return Tabs;
                case SqlCompletionKind.Procedure:
                case SqlCompletionKind.ScalarFunction:
                case SqlCompletionKind.TableFunction:
                case SqlCompletionKind.Function:
                case SqlCompletionKind.Parameter:
                case SqlCompletionKind.Variable:
                    return Routs;
                case SqlCompletionKind.Snippet:
                    return Snips;
                default:
                    return Kws;
            }
        }
    }
}
