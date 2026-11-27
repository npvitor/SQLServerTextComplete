using System;
using System.ComponentModel.Composition;
using System.Threading;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Formatting;
using SqlTextComplete.Core.Parsing;
using SqlTextComplete.Ssms.Completion;
using SqlTextComplete.Ssms.Connection;
using SqlTextComplete.Ssms.Infrastructure;

namespace SqlTextComplete.Ssms.Commands
{
    /// <summary>Digitação: maiúsculas automáticas em palavras-chave e Tab para expandir SELECT *.</summary>
    [Export(typeof(ICommandHandler))]
    [Name("SqlTextComplete.TypingHandler")]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    // Precisa envolver o handler de completação do editor. Ele insere o caractere (next), pergunta à sessão se deve
    // confirmar com ele, desfaz a inserção e confirma. Se rodássemos dentro desse "next", RestartStaleSession veria
    // a palavra terminada por , ( . ; e encerraria a sessão antes da pergunta: nada era confirmado.
    [Order(Before = "CompletionCommandHandler")]
    internal sealed class SqlTypingHandler :
        IChainedCommandHandler<TypeCharCommandArgs>,
        IChainedCommandHandler<ReturnKeyCommandArgs>,
        IChainedCommandHandler<TabKeyCommandArgs>
    {
        [Import] internal SqlServices Services = null;
        [Import] internal IAsyncCompletionBroker Broker = null;

        public string DisplayName => "SQL Text Complete";

        private bool Active(ITextView view, out SettingsData settings)
        {
            settings = null;
            if (Services == null) return false;
            settings = Services.Settings.Current;
            return settings.Enabled && Services.IsSql(view.TextBuffer);
        }

        public CommandState GetCommandState(TypeCharCommandArgs args, Func<CommandState> next) => next();
        public CommandState GetCommandState(ReturnKeyCommandArgs args, Func<CommandState> next) => next();
        public CommandState GetCommandState(TabKeyCommandArgs args, Func<CommandState> next) => next();

        public void ExecuteCommand(TypeCharCommandArgs args, Action next, CommandExecutionContext ctx)
        {
            next();
            char c = args.TypedChar;
            try
            {
                if ((c == ' ' || c == '(' || c == ',' || c == ';' || c == ')' || c == '\t') &&
                    Active(args.TextView, out var s) && s.UppercaseKeywordsWhileTyping)
                {
                    var caret = args.TextView.Caret.Position.BufferPosition;
                    if (caret.Snapshot.TextBuffer == args.SubjectBuffer)
                        FixCase(args.SubjectBuffer, caret.Position - 1, s, c == '(');
                }
            }
            catch (Exception ex)
            {
                Log.Error("TypeChar", ex);
            }

            try
            {
                RestartStaleSession(args.TextView, args.SubjectBuffer, c);
            }
            catch (Exception ex)
            {
                Log.Error("Reabrir completação", ex);
            }
        }

        /// <summary>
        /// A lista aberta numa palavra ("SELECT") não pode sobreviver ao fim dela: ao digitar espaço/operador,
        /// fecha a sessão e, se o novo ponto pede lista (ex.: "FROM ", "alias."), abre outra no contexto certo.
        /// </summary>
        private void RestartStaleSession(ITextView view, ITextBuffer buffer, char c)
        {
            if (Broker == null || SqlTokenizer.IsIdentifierPart(c))
                return; // letras/dígitos nunca encerram a palavra
            var session = Broker.GetSession(view);
            if (session == null || session.IsDismissed || !session.Properties.ContainsProperty(SqlCompletionSource.OwnSessionKey))
                return;
            if (!Active(view, out _))
                return;
            var caret = view.Caret.Position.BufferPosition;
            if (caret.Snapshot.TextBuffer != buffer)
                return;
            if (!IdentifierHelper.IsWordBroken(session.ApplicableToSpan.GetText(caret.Snapshot)))
                return;

            session.Dismiss();

            if (c != ' ' && c != '.' && c != '[')
                return;
            if (!CompletionEngine.ShouldTrigger(caret.Snapshot.GetText(0, caret.Position), caret.Position, c))
                return;
            var trigger = new CompletionTrigger(CompletionTriggerReason.Insertion, caret.Snapshot, c);
            var next = Broker.TriggerCompletion(view, trigger, caret, CancellationToken.None);
            next?.OpenOrUpdate(trigger, caret, CancellationToken.None);
        }

        public void ExecuteCommand(ReturnKeyCommandArgs args, Action next, CommandExecutionContext ctx)
        {
            try
            {
                if (Active(args.TextView, out var s) && s.UppercaseKeywordsWhileTyping && !Broker.IsCompletionActive(args.TextView))
                {
                    var caret = args.TextView.Caret.Position.BufferPosition;
                    if (caret.Snapshot.TextBuffer == args.SubjectBuffer)
                        FixCase(args.SubjectBuffer, caret.Position, s, false);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Return", ex);
            }
            next();
        }

        public void ExecuteCommand(TabKeyCommandArgs args, Action next, CommandExecutionContext ctx)
        {
            try
            {
                var view = args.TextView;
                if (Active(view, out var s) && s.ExpandStarOnTab && view.Selection.IsEmpty && !Broker.IsCompletionActive(view))
                {
                    var caret = view.Caret.Position.BufferPosition;
                    if (caret.Position > 0 && caret.Snapshot.TextBuffer == args.SubjectBuffer && caret.Snapshot[caret.Position - 1] == '*')
                    {
                        var conn = s.LoadDatabaseMetadata ? Services.Connections.GetForView(view) : null;
                        string text = caret.Snapshot.GetText();
                        var md = conn == null
                            ? (Core.Metadata.IMetadataProvider)Core.Metadata.EmptyMetadataProvider.Instance
                            // waitMs = 0: na thread de UI nunca espera o banco; usa só o que já está em cache
                            : new RequestMetadataProvider(Services.Metadata, conn, ScriptAnalyzer.FindUseDatabase(text, caret.Position), 0);
                        var edit = EditorFeatures.TryExpandStar(text, caret.Position, md,
                            view.Options.GetOptionValue(DefaultOptions.NewLineCharacterOptionId));
                        if (edit != null)
                        {
                            args.SubjectBuffer.Replace(new Span(edit.Start, edit.Length), edit.Text);
                            return; // Tab consumido
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Tab", ex);
            }
            next();
        }

        private static void FixCase(ITextBuffer buffer, int wordEnd, SettingsData s, bool paren)
        {
            if (wordEnd <= 0) return;
            var snap = buffer.CurrentSnapshot;
            // só o trecho até a palavra (barato) — a checagem de comentário/string olha apenas o lote atual
            var edit = EditorFeatures.TryFixKeywordCase(snap.GetText(0, wordEnd), wordEnd, s.ParsedKeywordCase, paren);
            if (edit != null)
                buffer.Replace(new Span(edit.Start, edit.Length), edit.Text);
        }
    }

    /// <summary>Editar &gt; Avançado &gt; Formatar Documento (Ctrl+K, Ctrl+D) e Formatar Seleção (Ctrl+K, Ctrl+F).</summary>
    [Export(typeof(ICommandHandler))]
    [Name("SqlTextComplete.FormatHandler")]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    internal sealed class SqlFormatHandler :
        ICommandHandler<FormatDocumentCommandArgs>,
        ICommandHandler<FormatSelectionCommandArgs>
    {
        [Import] internal SqlServices Services = null;

        public string DisplayName => "SQL Text Complete - Formatar";

        private bool Active(ITextView view, out SettingsData settings) => IsActive(Services, view, out settings);

        internal static bool IsActive(SqlServices services, ITextView view, out SettingsData settings)
        {
            settings = services?.Settings.Current;
            return settings != null && settings.Enabled && settings.Formatter && services.IsSql(view.TextBuffer);
        }

        public CommandState GetCommandState(FormatDocumentCommandArgs args) =>
            Active(args.TextView, out _) ? CommandState.Available : CommandState.Unspecified;

        public CommandState GetCommandState(FormatSelectionCommandArgs args) =>
            Active(args.TextView, out _) ? CommandState.Available : CommandState.Unspecified;

        public bool ExecuteCommand(FormatDocumentCommandArgs args, CommandExecutionContext ctx)
        {
            if (!Active(args.TextView, out var s)) return false;
            return FormatDocument(args.SubjectBuffer, s);
        }

        public bool ExecuteCommand(FormatSelectionCommandArgs args, CommandExecutionContext ctx)
        {
            if (!Active(args.TextView, out var s)) return false;
            return FormatSelection(args.TextView, args.SubjectBuffer, s);
        }

        /// <summary>Formata o documento inteiro.</summary>
        internal static bool FormatDocument(ITextBuffer buffer, SettingsData s) =>
            FormatSpan(buffer, new Span(0, buffer.CurrentSnapshot.Length), 0, s);

        /// <summary>Formata as linhas da seleção (ou o documento, se não houver seleção).</summary>
        internal static bool FormatSelection(ITextView view, ITextBuffer buffer, SettingsData s)
        {
            try
            {
                if (view.Selection.IsEmpty)
                    return FormatDocument(buffer, s);

                // linhas inteiras da seleção; mantém o nível de indentação da primeira linha
                var sel = view.Selection.StreamSelectionSpan.SnapshotSpan;
                if (sel.Snapshot.TextBuffer != buffer) return false;
                var first = sel.Start.GetContainingLine();
                var last = (sel.End.Position > sel.Start.Position && sel.End == sel.End.GetContainingLine().Start
                    ? sel.Snapshot.GetLineFromPosition(sel.End.Position - 1)
                    : sel.End.GetContainingLine());
                int level = IndentLevel(first.GetText(), s.ToFormatOptions().IndentSize);
                return FormatSpan(buffer, Span.FromBounds(first.Start, last.End), level, s);
            }
            catch (Exception ex)
            {
                Log.Error("Formatar seleção", ex);
                return true;
            }
        }

        /// <summary>Nível de indentação em colunas visuais (tab avança até o próximo múltiplo do tamanho).</summary>
        internal static int IndentLevel(string line, int indentSize)
        {
            if (indentSize < 1) indentSize = 4;
            int col = 0;
            foreach (char ch in line)
            {
                if (ch == ' ') col++;
                else if (ch == '\t') col += indentSize - (col % indentSize);
                else break;
            }
            return col / indentSize;
        }

        private static bool FormatSpan(ITextBuffer buffer, Span span, int baseIndent, SettingsData s)
        {
            try
            {
                var snap = buffer.CurrentSnapshot;
                string original = snap.GetText(span);
                string formatted = new SqlFormatter(s.ToFormatOptions()).Format(original, baseIndent);
                if (formatted == original) return true;

                if (!SqlFormatter.IsEquivalent(original, formatted))
                {
                    Log.Info("Formatação cancelada: o resultado alteraria tokens do script (nenhuma mudança foi aplicada).");
                    return true;
                }
                buffer.Replace(span, formatted); // uma única etapa de desfazer (Ctrl+Z)
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Formatar", ex);
                return true;
            }
        }
    }
}
