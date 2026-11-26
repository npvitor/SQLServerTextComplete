using System;
using System.ComponentModel.Composition;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using SqlTextComplete.Ssms.Infrastructure;
using IServiceProvider = System.IServiceProvider;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace SqlTextComplete.Ssms.Commands
{
    /// <summary>
    /// Ctrl+Shift+R: o SSMS já usa esse atalho para "Atualizar Cache Local" do IntelliSense. Em vez de criar um segundo
    /// atalho (conflito), escutamos o PRÓPRIO comando nativo no editor SQL: limpamos o cache da extensão e repassamos o
    /// comando ao SSMS. Funciona com qualquer atalho que o usuário tenha associado a ele, e mesmo com o IntelliSense
    /// nativo desligado (mantemos o comando habilitado).
    /// </summary>
    [Export(typeof(IVsTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Editable)]
    internal sealed class NativeRefreshInterceptorProvider : IVsTextViewCreationListener
    {
        [Import] internal SqlServices Services = null;
        [Import] internal IVsEditorAdaptersFactoryService Adapters = null;
        [Import] internal SVsServiceProvider ServiceProvider = null;

        public void VsTextViewCreated(IVsTextView textViewAdapter)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var view = Adapters.GetWpfTextView(textViewAdapter);
                if (view == null || !Services.IsSql(view.TextBuffer))
                    return;

                // primeira abertura de um editor SQL por este usuário: aplica a opção do instalador
                // ("Desativar o IntelliSense nativo") uma única vez
                NativeIntelliSense.ApplyFirstRun(Services.UnifiedSettings);

                if (!NativeRefreshCommand.TryResolve(ServiceProvider, out var guid, out var id))
                    return;

                var filter = new NativeRefreshFilter(Services, ServiceProvider, guid, id);
                if (textViewAdapter.AddCommandFilter(filter, out var next) == VSConstants.S_OK)
                    filter.Next = next;
            }
            catch (Exception ex)
            {
                Log.Error("Interceptar Atualizar Cache Local", ex);
            }
        }
    }

    /// <summary>Descobre (uma vez por sessão) o GUID/ID do comando nativo "Atualizar Cache Local".</summary>
    internal static class NativeRefreshCommand
    {
        private static readonly string[] CandidateNames =
        {
            "Edit.IntelliSense.RefreshLocalCache", "Edit.RefreshLocalCache", "IntelliSense.RefreshLocalCache",
        };

        private static bool _done, _found;
        private static Guid _guid;
        private static uint _id;

        public static bool TryResolve(IServiceProvider sp, out Guid guid, out uint id)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_done)
            {
                _done = true;
                _found = ResolveByName(sp) || ResolveByEnumeration(sp);
                Log.Info(_found
                    ? $"Ctrl+Shift+R (Atualizar Cache Local) também recarrega os metadados da extensão."
                    : "Comando nativo 'Atualizar Cache Local' não encontrado; use o menu Ferramentas > SQL Text Complete.");
            }
            guid = _guid;
            id = _id;
            return _found;
        }

        private static bool ResolveByName(IServiceProvider sp)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(sp.GetService(typeof(SVsCmdNameMapping)) is IVsCmdNameMapping map))
                return false;
            foreach (var name in CandidateNames)
            {
                if (map.MapNameToGUIDID(name, out var g, out var i) == VSConstants.S_OK && g != Guid.Empty)
                {
                    _guid = g;
                    _id = i;
                    return true;
                }
            }
            return false;
        }

        private static bool ResolveByEnumeration(IServiceProvider sp)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(sp.GetService(typeof(DTE)) is DTE dte))
                return false;
            foreach (Command c in dte.Commands)
            {
                string name;
                try { name = c.Name; } catch { continue; }
                if (name == null || name.IndexOf("RefreshLocalCache", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                _guid = new Guid(c.Guid);
                _id = (uint)c.ID;
                return true;
            }
            return false;
        }
    }

    internal sealed class NativeRefreshFilter : IOleCommandTarget
    {
        private readonly SqlServices _services;
        private readonly IServiceProvider _sp;
        private readonly Guid _guid;
        private readonly uint _id;

        public NativeRefreshFilter(SqlServices services, IServiceProvider sp, Guid guid, uint id)
        {
            _services = services;
            _sp = sp;
            _guid = guid;
            _id = id;
        }

        public IOleCommandTarget Next { get; set; }

        public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
        {
            int hr = Next?.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
            if (pguidCmdGroup == _guid && prgCmds != null)
            {
                for (int i = 0; i < cCmds && i < prgCmds.Length; i++)
                {
                    if (prgCmds[i].cmdID != _id) continue;
                    // mantém o comando habilitado mesmo com o IntelliSense nativo desligado
                    prgCmds[i].cmdf |= (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                    hr = VSConstants.S_OK;
                }
            }
            return hr;
        }

        public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
            if (pguidCmdGroup != _guid || nCmdID != _id)
                return Next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut) ?? (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;

            try
            {
                _services.Metadata.Clear();
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_sp.GetService(typeof(SVsStatusbar)) is IVsStatusbar bar)
                    bar.SetText("SQL Text Complete: metadados recarregados (a próxima sugestão busca do servidor).");
            }
            catch (Exception ex)
            {
                Log.Error("Recarregar metadados (Ctrl+Shift+R)", ex);
            }

            // repassa ao SSMS (atualiza também o IntelliSense nativo, se estiver ligado)
            int hr = Next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut) ?? VSConstants.S_OK;
            return hr == (int)OleConstants.OLECMDERR_E_NOTSUPPORTED || hr == (int)OleConstants.OLECMDERR_E_DISABLED ? VSConstants.S_OK : hr;
        }
    }
}
