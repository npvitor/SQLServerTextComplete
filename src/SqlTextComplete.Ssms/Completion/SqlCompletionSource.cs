using System;
using System.Collections.Immutable;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Core.Parsing;
using SqlTextComplete.Ssms.Connection;
using SqlTextComplete.Ssms.Infrastructure;

namespace SqlTextComplete.Ssms.Completion
{
    [Export(typeof(IAsyncCompletionSourceProvider))]
    [Name("SqlTextComplete.CompletionSource")]
    [ContentType("text")]
    internal sealed class SqlCompletionSourceProvider : IAsyncCompletionSourceProvider
    {
        [Import] internal SqlServices Services = null;

        public IAsyncCompletionSource GetOrCreate(ITextView textView) =>
            textView.Properties.GetOrCreateSingletonProperty(() => new SqlCompletionSource(textView, Services));
    }

    internal sealed class SqlCompletionSource : IAsyncCompletionSource
    {
        /// <summary>Chave na sessão: true = modo sugestão (nada pré-selecionado com força).</summary>
        internal static readonly object SuggestionModeKey = new object();
        /// <summary>Chave na sessão: a sessão é nossa.</summary>
        internal static readonly object OwnSessionKey = new object();

        private const int MaxItems = 5000;
        private const int FirstLoadWaitMs = 1500;

        private readonly ITextView _view;
        private readonly SqlServices _services;
        private ConnectionDescriptor _pendingConnection;

        public SqlCompletionSource(ITextView view, SqlServices services)
        {
            _view = view;
            _services = services;
        }

        public CompletionStartData InitializeCompletion(CompletionTrigger trigger, SnapshotPoint triggerLocation, CancellationToken token)
        {
            try
            {
                var settings = _services.Settings.Current;
                if (!settings.Enabled || !_services.IsSql(triggerLocation.Snapshot.TextBuffer))
                    return CompletionStartData.DoesNotParticipateInCompletion;

                var snapshot = triggerLocation.Snapshot;
                int caret = triggerLocation.Position;
                bool start;
                switch (trigger.Reason)
                {
                    case CompletionTriggerReason.Insertion:
                    {
                        // checagem barata: só o lote atual, sem copiar o documento inteiro se não precisar
                        char c = trigger.Character;
                        if (!(SqlTokenizer.IsIdentifierStart(c) || c == '[' || c == '.' || c == ' '))
                            return CompletionStartData.DoesNotParticipateInCompletion;
                        start = CompletionEngine.ShouldTrigger(snapshot.GetText(0, caret), caret, c);
                        break;
                    }
                    case CompletionTriggerReason.Invoke:
                    case CompletionTriggerReason.InvokeAndCommitIfUnique:
                        start = !ScriptAnalyzer.IsInsideCommentOrStringFast(snapshot.GetText(0, caret), caret);
                        break;
                    default:
                        start = false;
                        break;
                }
                if (!start)
                    return CompletionStartData.DoesNotParticipateInCompletion;

                // thread de UI: captura a conexão da janela ativa
                _pendingConnection = settings.LoadDatabaseMetadata ? _services.Connections.GetForView(_view) : null;
                if (_pendingConnection != null)
                    _services.Metadata.CacheSeconds = settings.MetadataCacheSeconds;

                var line = snapshot.GetLineFromPosition(caret);
                var lineText = line.GetText();
                IdentifierHelper.FindWordSpan(lineText, caret - line.Start.Position, out int ws, out int we);
                return new CompletionStartData(CompletionParticipation.ProvidesItems,
                    new SnapshotSpan(snapshot, line.Start.Position + ws, we - ws));
            }
            catch (Exception ex)
            {
                Log.Error("InitializeCompletion", ex);
                return CompletionStartData.DoesNotParticipateInCompletion;
            }
        }

        public Task<CompletionContext> GetCompletionContextAsync(IAsyncCompletionSession session, CompletionTrigger trigger,
            SnapshotPoint triggerLocation, SnapshotSpan applicableToSpan, CancellationToken token)
        {
            var conn = _pendingConnection;
            var options = _services.Settings.Current.ToCompletionOptions();
            session.Properties[OwnSessionKey] = true;

            return Task.Run(() =>
            {
                try
                {
                    var snapshot = triggerLocation.Snapshot;
                    string text = snapshot.GetText();
                    int caret = triggerLocation.Position;

                    IMetadataProvider md = EmptyMetadataProvider.Instance;
                    if (conn != null)
                    {
                        var db = ScriptAnalyzer.FindUseDatabase(text, caret); // validado contra o servidor
                        md = new RequestMetadataProvider(_services.Metadata, conn, db, FirstLoadWaitMs);
                    }
                    token.ThrowIfCancellationRequested();

                    var result = new CompletionEngine(options).GetCompletions(text, caret, md);
                    session.Properties[SuggestionModeKey] = result.SuggestionMode;

                    var builder = ImmutableArray.CreateBuilder<CompletionItem>(Math.Min(result.Items.Count, MaxItems));
                    foreach (var ci in result.Items.OrderBy(i => i.Priority).Take(MaxItems))
                    {
                        var item = new CompletionItem(
                            displayText: ci.DisplayText,
                            source: this,
                            icon: CompletionIcons.IconFor(ci.Kind),
                            filters: CompletionIcons.FiltersFor(ci.Kind),
                            suffix: ci.Suffix ?? string.Empty,
                            insertText: ci.InsertText,
                            sortText: ci.Priority.ToString("D3") + ci.DisplayText,
                            filterText: ci.FilterText ?? ci.DisplayText,
                            attributeIcons: ImmutableArray<ImageElement>.Empty);
                        item.Properties[typeof(SqlCompletionItem)] = ci;
                        builder.Add(item);
                    }

                    var filters = CompletionIcons.AllFilters
                        .Select(f => new CompletionFilterWithState(f, isAvailable: true))
                        .ToImmutableArray();
                    return new CompletionContext(builder.ToImmutable(), null,
                        result.SuggestionMode ? InitialSelectionHint.SoftSelection : InitialSelectionHint.RegularSelection,
                        filters);
                }
                catch (OperationCanceledException)
                {
                    return CompletionContext.Empty;
                }
                catch (Exception ex)
                {
                    Log.Error("GetCompletionContextAsync", ex);
                    return CompletionContext.Empty;
                }
            }, token);
        }

        public Task<object> GetDescriptionAsync(IAsyncCompletionSession session, CompletionItem item, CancellationToken token)
        {
            object desc = item.Properties.TryGetProperty(typeof(SqlCompletionItem), out SqlCompletionItem ci) ? ci.Description : null;
            return Task.FromResult(desc ?? (object)string.Empty);
        }
    }
}
