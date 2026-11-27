using System;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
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
    /// Formatar Documento (Ctrl+K, Ctrl+D) e Formatar Seleção (Ctrl+K, Ctrl+F) no editor SQL.
    /// No SSMS 22 o comando é atendido pelo filtro legado do editor T-SQL antes de chegar aos handlers
    /// modernos (<see cref="SqlFormatHandler"/>), então interceptamos também na cadeia de IOleCommandTarget.
    /// Com a extensão pausada ou o formatador desligado, o comando segue para o SSMS sem mudança.
    /// </summary>
    [Export(typeof(IVsTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    internal sealed class FormatCommandFilterProvider : IVsTextViewCreationListener
    {
        [Import] internal SqlServices Services = null;
        [Import] internal IVsEditorAdaptersFactoryService Adapters = null;

        public void VsTextViewCreated(IVsTextView textViewAdapter)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var view = Adapters.GetWpfTextView(textViewAdapter);
                if (view == null || !Services.IsSql(view.TextBuffer))
                    return;

                var filter = new FormatCommandFilter(Services, view);
                if (textViewAdapter.AddCommandFilter(filter, out var next) == VSConstants.S_OK)
                    filter.Next = next;
            }
            catch (Exception ex)
            {
                Log.Error("Interceptar Formatar Documento", ex);
            }
        }
    }

    internal sealed class FormatCommandFilter : IOleCommandTarget
    {
        private static readonly Guid Std2K = VSConstants.VSStd2K;
        private const uint FormatDocumentId = (uint)VSConstants.VSStd2KCmdID.FORMATDOCUMENT;
        private const uint FormatSelectionId = (uint)VSConstants.VSStd2KCmdID.FORMATSELECTION;

        private readonly SqlServices _services;
        private readonly IWpfTextView _view;

        public FormatCommandFilter(SqlServices services, IWpfTextView view)
        {
            _services = services;
            _view = view;
        }

        public IOleCommandTarget Next { get; set; }

        private static bool IsFormat(Guid group, uint id) =>
            group == Std2K && (id == FormatDocumentId || id == FormatSelectionId);

        public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
        {
            int hr = Next?.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
            if (pguidCmdGroup != Std2K || prgCmds == null || !SqlFormatHandler.IsActive(_services, _view, out _))
                return hr;

            for (int i = 0; i < cCmds && i < prgCmds.Length; i++)
            {
                if (!IsFormat(pguidCmdGroup, prgCmds[i].cmdID)) continue;
                prgCmds[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                hr = VSConstants.S_OK;
            }
            return hr;
        }

        public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
            if (IsFormat(pguidCmdGroup, nCmdID) && SqlFormatHandler.IsActive(_services, _view, out var s))
            {
                try
                {
                    var buffer = _view.TextBuffer;
                    if (nCmdID == FormatDocumentId)
                        SqlFormatHandler.FormatDocument(buffer, s);
                    else
                        SqlFormatHandler.FormatSelection(_view, buffer, s);
                    return VSConstants.S_OK;
                }
                catch (Exception ex)
                {
                    Log.Error("Formatar", ex);
                    return VSConstants.S_OK;
                }
            }
            return Next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }
    }
}
