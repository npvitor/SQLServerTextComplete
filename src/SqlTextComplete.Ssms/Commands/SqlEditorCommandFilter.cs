using System;
using System.ComponentModel.Composition;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Ssms.Infrastructure;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace SqlTextComplete.Ssms.Commands
{
    /// <summary>
    /// Comandos do editor SQL que o SSMS 22 atende no filtro legado do editor T-SQL, antes dos handlers modernos.
    /// Com o IntelliSense nativo desligado, esse filtro não faz nada com eles (ou os marca como desabilitados),
    /// então os interceptamos na cadeia de IOleCommandTarget:
    /// <list type="bullet">
    /// <item>Formatar Documento (Ctrl+K, Ctrl+D) e Formatar Seleção (Ctrl+K, Ctrl+F);</item>
    /// <item>Completar Palavra (Ctrl+Espaço) e Listar Membros (Ctrl+J): reabrem a lista na palavra do cursor,
    /// no meio ou no fim dela (sempre mostra a lista; não confirma sozinho mesmo com um único item).</item>
    /// </list>
    /// Com a extensão pausada, os comandos seguem para o SSMS sem mudança.
    /// </summary>
    [Export(typeof(IVsTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    internal sealed class SqlEditorCommandFilterProvider : IVsTextViewCreationListener
    {
        [Import] internal SqlServices Services = null;
        [Import] internal IVsEditorAdaptersFactoryService Adapters = null;
        [Import] internal IAsyncCompletionBroker Broker = null;

        public void VsTextViewCreated(IVsTextView textViewAdapter)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var view = Adapters.GetWpfTextView(textViewAdapter);
                if (view == null || !Services.IsSql(view.TextBuffer))
                    return;

                var filter = new SqlEditorCommandFilter(Services, Broker, view);
                if (textViewAdapter.AddCommandFilter(filter, out var next) == VSConstants.S_OK)
                    filter.Next = next;
            }
            catch (Exception ex)
            {
                Log.Error("Interceptar comandos do editor SQL", ex);
            }
        }
    }

    internal sealed class SqlEditorCommandFilter : IOleCommandTarget
    {
        private static readonly Guid Std2K = VSConstants.VSStd2K;
        private const uint FormatDocumentId = (uint)VSConstants.VSStd2KCmdID.FORMATDOCUMENT;
        private const uint FormatSelectionId = (uint)VSConstants.VSStd2KCmdID.FORMATSELECTION;
        private const uint CompleteWordId = (uint)VSConstants.VSStd2KCmdID.COMPLETEWORD;
        private const uint ShowMemberListId = (uint)VSConstants.VSStd2KCmdID.SHOWMEMBERLIST;

        private readonly SqlServices _services;
        private readonly IAsyncCompletionBroker _broker;
        private readonly IWpfTextView _view;

        public SqlEditorCommandFilter(SqlServices services, IAsyncCompletionBroker broker, IWpfTextView view)
        {
            _services = services;
            _broker = broker;
            _view = view;
        }

        public IOleCommandTarget Next { get; set; }

        private static bool IsFormat(uint id) => id == FormatDocumentId || id == FormatSelectionId;
        private static bool IsCompletion(uint id) => id == CompleteWordId || id == ShowMemberListId;

        private bool CompletionActive()
        {
            var s = _services?.Settings.Current;
            return s != null && s.Enabled && _broker != null && _services.IsSql(_view.TextBuffer);
        }

        private bool Handles(uint id) =>
            (IsFormat(id) && SqlFormatHandler.IsActive(_services, _view, out _)) ||
            (IsCompletion(id) && CompletionActive());

        public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
        {
            int hr = Next?.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
            if (pguidCmdGroup != Std2K || prgCmds == null)
                return hr;

            for (int i = 0; i < cCmds && i < prgCmds.Length; i++)
            {
                if (!Handles(prgCmds[i].cmdID)) continue;
                // com o IntelliSense nativo desligado o SSMS desabilita Ctrl+Espaço/Ctrl+J: mantemos habilitados
                prgCmds[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                hr = VSConstants.S_OK;
            }
            return hr;
        }

        public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
            if (pguidCmdGroup == Std2K)
            {
                if (IsFormat(nCmdID) && SqlFormatHandler.IsActive(_services, _view, out var s))
                {
                    try
                    {
                        var buffer = _view.TextBuffer;
                        if (nCmdID == FormatDocumentId)
                            SqlFormatHandler.FormatDocument(buffer, s);
                        else
                            SqlFormatHandler.FormatSelection(_view, buffer, s);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Formatar", ex);
                    }
                    return VSConstants.S_OK;
                }

                if (IsCompletion(nCmdID) && CompletionActive())
                {
                    try
                    {
                        OpenCompletionAtCaret();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Abrir lista (Ctrl+Espaço)", ex);
                    }
                    return VSConstants.S_OK;
                }
            }
            return Next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>Abre (ou reabre) a lista na palavra do cursor, com o contexto atual do script.</summary>
        private void OpenCompletionAtCaret()
        {
            var caret = _view.Caret.Position.BufferPosition;
            if (caret.Snapshot.TextBuffer != _view.TextBuffer)
                return;

            // lista aberta numa posição antiga (ou de outra palavra): recomeça no ponto atual
            var existing = _broker.GetSession(_view);
            if (existing != null && !existing.IsDismissed)
                existing.Dismiss();

            var trigger = new CompletionTrigger(CompletionTriggerReason.Invoke, caret.Snapshot);
            var session = _broker.TriggerCompletion(_view, trigger, caret, CancellationToken.None);
            session?.OpenOrUpdate(trigger, caret, CancellationToken.None);
        }
    }
}
