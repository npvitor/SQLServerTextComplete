using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Threading;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Ssms.Infrastructure;

namespace SqlTextComplete.Ssms.Completion
{
    [Export(typeof(IAsyncCompletionCommitManagerProvider))]
    [Name("SqlTextComplete.CommitManager")]
    [ContentType("text")]
    internal sealed class SqlCommitManagerProvider : IAsyncCompletionCommitManagerProvider
    {
        public IAsyncCompletionCommitManager GetOrCreate(ITextView textView) =>
            textView.Properties.GetOrCreateSingletonProperty(() => new SqlCommitManager(textView));
    }

    /// <summary>
    /// Confirma com Tab/Enter e, conforme o tipo do item, com . , ( ) ; =
    /// Insere snippets multilinha respeitando a indentação e posiciona o cursor no marcador.
    /// </summary>
    internal sealed class SqlCommitManager : IAsyncCompletionCommitManager
    {
        private static readonly char[] CommitChars = { '.', ',', '(', ')', ';', '=' };
        private readonly ITextView _view;

        public SqlCommitManager(ITextView view)
        {
            _view = view;
        }

        public IEnumerable<char> PotentialCommitCharacters => CommitChars;

        public bool ShouldCommitCompletion(IAsyncCompletionSession session, SnapshotPoint location, char typedChar, CancellationToken token) =>
            session.Properties.ContainsProperty(SqlCompletionSource.OwnSessionKey);

        public CommitResult TryCommit(IAsyncCompletionSession session, ITextBuffer buffer, CompletionItem item, char typedChar, CancellationToken token)
        {
            if (!item.Properties.TryGetProperty(typeof(SqlCompletionItem), out SqlCompletionItem ci))
                return CommitResult.Unhandled;

            try
            {
                var span = session.ApplicableToSpan.GetSpan(buffer.CurrentSnapshot);
                bool explicitKey = typedChar == '\0' || typedChar == '\t' || typedChar == '\n' || typedChar == '\r';
                if (!explicitKey && !CompletionEngine.ShouldCommitOnChar(ci, span.GetText(), typedChar))
                    return new CommitResult(isHandled: true, behavior: CommitBehavior.CancelCommit);

                string insert = explicitKey ? ci.InsertText ?? ci.DisplayText : CompletionEngine.InsertTextForCommitChar(ci, typedChar);
                int caretOffset = -1;
                int marker = insert.IndexOf(SnippetCatalog.CaretMarker, StringComparison.Ordinal);
                string before = marker >= 0 ? insert.Substring(0, marker) : insert;
                string after = marker >= 0 ? insert.Substring(marker + SnippetCatalog.CaretMarker.Length) : string.Empty;

                if (insert.IndexOf('\n') >= 0)
                {
                    var line = span.Start.GetContainingLine();
                    var lineText = line.GetText();
                    int n = 0;
                    while (n < lineText.Length && (lineText[n] == ' ' || lineText[n] == '\t')) n++;
                    string indent = lineText.Substring(0, n);
                    string nl = line.LineBreakLength > 0 ? line.GetLineBreakText() : Environment.NewLine;
                    before = before.Replace("\n", nl + indent);
                    after = after.Replace("\n", nl + indent);
                }

                if (marker >= 0) caretOffset = before.Length;

                using (var edit = buffer.CreateEdit())
                {
                    edit.Replace(span, before + after);
                    edit.Apply();
                }

                if (caretOffset >= 0 && ReferenceEquals(_view.TextBuffer, buffer))
                    _view.Caret.MoveTo(new SnapshotPoint(buffer.CurrentSnapshot, span.Start.Position + caretOffset));

                return new CommitResult(isHandled: true, behavior: CommitBehavior.None);
            }
            catch (Exception ex)
            {
                Log.Error("TryCommit", ex);
                return CommitResult.Unhandled;
            }
        }
    }
}
