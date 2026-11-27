using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Core.Completion;

namespace SqlTextComplete.Ssms.Completion
{
    [Export(typeof(IAsyncCompletionItemManagerProvider))]
    [Name("SqlTextComplete.ItemManager")]
    [ContentType("text")]
    // O editor registra o "DefaultCompletionItemManager" para o mesmo tipo "text" e usa o primeiro da ordem.
    // Sem isto, o padrão vencia nos editores SQL: lista em ordem alfabética, sessão viva depois do fim da palavra
    // e . , ( ) ; = sem confirmar o item. Sessões que não são nossas (JSON, XML, IntelliSense nativo...) são
    // repassadas ao gerenciador padrão, então os outros editores continuam como antes.
    [Order(Before = DefaultManagerName)]
    internal sealed class SqlItemManagerProvider : IAsyncCompletionItemManagerProvider
    {
        internal const string DefaultManagerName = "DefaultCompletionItemManager";

        [ImportMany]
        internal IEnumerable<Lazy<IAsyncCompletionItemManagerProvider, IDictionary<string, object>>> AllProviders = null;

        public IAsyncCompletionItemManager GetOrCreate(ITextView textView) =>
            textView.Properties.GetOrCreateSingletonProperty(() => new SqlItemManager(FindDefault(textView)));

        private IAsyncCompletionItemManager FindDefault(ITextView textView)
        {
            try
            {
                var provider = AllProviders?.FirstOrDefault(p =>
                    p.Metadata != null && p.Metadata.TryGetValue("Name", out var n) && n is string s &&
                    string.Equals(s, DefaultManagerName, StringComparison.Ordinal));
                return provider?.Value.GetOrCreate(textView);
            }
            catch (Exception ex)
            {
                Infrastructure.Log.Error("Gerenciador de completação padrão", ex);
                return null;
            }
        }
    }

    /// <summary>
    /// Filtra e ordena a lista a cada tecla: exato &gt; prefixo &gt; iniciais (CamelCase/_) &gt; contém.
    /// Pré-seleção "forte" só quando o casamento é bom; caso contrário, seleção suave (Enter não confirma).
    /// </summary>
    internal sealed class SqlItemManager : IAsyncCompletionItemManager
    {
        private const int MaxShown = 2000;
        private readonly IAsyncCompletionItemManager _fallback;

        public SqlItemManager(IAsyncCompletionItemManager fallback)
        {
            _fallback = fallback;
        }

        private bool Delegate(IAsyncCompletionSession session) =>
            _fallback != null && !session.Properties.ContainsProperty(SqlCompletionSource.OwnSessionKey);

        public Task<ImmutableArray<CompletionItem>> SortCompletionListAsync(IAsyncCompletionSession session,
            AsyncCompletionSessionInitialDataSnapshot data, CancellationToken token)
        {
            if (Delegate(session))
                return _fallback.SortCompletionListAsync(session, data, token);
            return Task.FromResult(data.InitialItemList
                .OrderBy(i => i.SortText, StringComparer.OrdinalIgnoreCase)
                .ToImmutableArray());
        }

        public Task<FilteredCompletionModel> UpdateCompletionListAsync(IAsyncCompletionSession session,
            AsyncCompletionSessionDataSnapshot data, CancellationToken token)
        {
            if (Delegate(session))
                return _fallback.UpdateCompletionListAsync(session, data, token);
            string typed = session.ApplicableToSpan.GetText(data.Snapshot);
            // a palavra terminou (espaço, operador, outra palavra): null encerra a sessão; o handler de digitação
            // reabre a lista no contexto novo (ex.: tabelas depois de "FROM ")
            if (IdentifierHelper.IsWordBroken(typed))
                return Task.FromResult<FilteredCompletionModel>(null);
            string pattern = Matcher.NormalizePattern(typed);
            bool suggestion = session.Properties.TryGetProperty(SqlCompletionSource.SuggestionModeKey, out bool s) && s;

            var selected = data.SelectedFilters.Where(f => f.IsSelected).Select(f => f.Filter).ToList();

            var matches = new List<(CompletionItem Item, MatchKind Kind, int Prio, List<MatchSpan> Spans)>();
            foreach (var item in data.InitialSortedItemList)
            {
                if (token.IsCancellationRequested) break;
                if (selected.Count > 0 && !item.Filters.Any(selected.Contains))
                    continue;

                item.Properties.TryGetProperty(typeof(SqlCompletionItem), out SqlCompletionItem ci);
                var spans = new List<MatchSpan>();
                var kind = Matcher.Match(item.FilterText, typed, spans);
                if (kind == MatchKind.None)
                    continue;
                if (ci != null && ci.Kind == SqlCompletionKind.Snippet && (pattern.Length == 0 || kind > MatchKind.Prefix))
                    continue; // snippets só pelo atalho
                matches.Add((item, kind, ci?.Priority ?? 50, spans));
            }

            var ordered = matches
                .OrderBy(m => m.Kind)
                .ThenBy(m => m.Prio)
                .ThenBy(m => m.Item.DisplayText, StringComparer.OrdinalIgnoreCase)
                .Take(MaxShown)
                .ToList();

            var items = ordered.Select(m =>
            {
                ImmutableArray<Span> hl = ImmutableArray<Span>.Empty;
                if (m.Spans.Count > 0 && string.Equals(m.Item.FilterText, m.Item.DisplayText, StringComparison.Ordinal))
                    hl = m.Spans.Where(x => x.Start + x.Length <= m.Item.DisplayText.Length)
                                .Select(x => new Span(x.Start, x.Length)).ToImmutableArray();
                return new CompletionItemWithHighlight(m.Item, hl);
            }).ToImmutableArray();

            // filtros: marca como disponíveis só os que têm itens
            var present = new HashSet<CompletionFilter>(data.InitialSortedItemList.SelectMany(i => i.Filters));
            var filters = data.SelectedFilters
                .Select(f => new CompletionFilterWithState(f.Filter, present.Contains(f.Filter), f.IsSelected))
                .ToImmutableArray();

            UpdateSelectionHint hint;
            if (ordered.Count == 0 || suggestion || pattern.Length == 0)
                hint = UpdateSelectionHint.SoftSelected;
            else if (ordered[0].Kind <= MatchKind.WordStart)
                hint = UpdateSelectionHint.Selected;
            else
                hint = UpdateSelectionHint.SoftSelected;

            CompletionItem unique = null;
            if (data.Trigger.Reason == CompletionTriggerReason.InvokeAndCommitIfUnique && ordered.Count == 1)
                unique = ordered[0].Item;

            return Task.FromResult(new FilteredCompletionModel(items, 0, filters, hint, centerSelection: true, uniqueItem: unique));
        }
    }
}
