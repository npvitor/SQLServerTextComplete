using System;
using System.ComponentModel.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using SqlTextComplete.Ssms.Infrastructure;
using Task = System.Threading.Tasks.Task;

namespace SqlTextComplete.Ssms.Menu
{
    /// <summary>
    /// Menu Ferramentas &gt; SQL Text Complete. Sem AutoLoad: o SSMS só carrega este pacote no primeiro clique.
    /// O registro está em SqlTextComplete.pkgdef (escrito à mão; os atributos abaixo documentam o mesmo registro).
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [Guid(PackageGuidString)]
    public sealed class SqlTextCompletePackage : AsyncPackage
    {
        public const string PackageGuidString = "3d8e6b4a-2f71-4c3e-9b5a-7c1d0e8f2a61";
        private static readonly Guid CmdSet = new Guid("5a2c9e17-8b43-4f6d-a0e2-91c7d3b5f480");
        private const int CmdToggle = 0x0100, CmdReload = 0x0101, CmdSettings = 0x0102, CmdLog = 0x0103, CmdUninstall = 0x0104;
        private const string SetupExeName = "SqlTextCompleteSetup.exe";

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            if (!(await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService mcs))
                return;

            var toggle = new OleMenuCommand(Safe(OnToggle), new CommandID(CmdSet, CmdToggle));
            toggle.BeforeQueryStatus += (s, e) =>
            {
                bool on = SettingsProvider.ReadFromDisk().Enabled;
                toggle.Checked = on;
                toggle.Text = on ? "Pausar SQL Text Complete" : "Ativar SQL Text Complete";
            };
            mcs.AddCommand(toggle);
            mcs.AddCommand(new OleMenuCommand(Safe(OnReload), new CommandID(CmdSet, CmdReload)));
            mcs.AddCommand(new OleMenuCommand(Safe(OnOpenSettings), new CommandID(CmdSet, CmdSettings)));
            mcs.AddCommand(new OleMenuCommand(Safe(OnOpenLog), new CommandID(CmdSet, CmdLog)));
            mcs.AddCommand(new OleMenuCommand(Safe(OnUninstall), new CommandID(CmdSet, CmdUninstall)));
        }

        /// <summary>
        /// Chama o instalador guardado na pasta da extensão (dentro do SSMS, que só administradores podem alterar).
        /// Com o SSMS aberto, a remoção desliga a extensão para a próxima abertura e agenda os arquivos em uso.
        /// </summary>
        private void OnUninstall()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var extDir = Path.GetDirectoryName(typeof(SqlTextCompletePackage).Assembly.Location);
            var exe = Path.Combine(extDir, SetupExeName);
            if (!File.Exists(exe))
            {
                VsShellUtilities.ShowMessageBox(this,
                    "O desinstalador não está na pasta da extensão (instalação feita por script).\n\n" +
                    "Feche o SSMS e rode uninstall.ps1 como Administrador, ou use o SqlTextCompleteSetup.exe.",
                    "SQL Text Complete", OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                return;
            }

            int answer = VsShellUtilities.ShowMessageBox(this,
                "Remover a extensão SQL Text Complete?\n\nO Windows vai pedir permissão de Administrador. " +
                "A extensão deixa de carregar na próxima vez que o SSMS for aberto.",
                "SQL Text Complete", OLEMSGICON.OLEMSGICON_QUERY, OLEMSGBUTTON.OLEMSGBUTTON_YESNO, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_SECOND);
            if (answer != 6) // IDYES
                return;

            var ideDir = Path.GetFullPath(Path.Combine(extDir, "..", ".."));
            System.Diagnostics.Process process;
            try
            {
                process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "/uninstall /quiet \"/ide:" + ideDir + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Status("SQL Text Complete: remoção cancelada.");
                return;
            }

            Status("SQL Text Complete: removendo...");
            var manifest = Path.Combine(extDir, "extension.vsixmanifest");
            _ = JoinableTaskFactory.RunAsync(async () =>
            {
                // espera o desinstalador fora da thread de UI; o resultado é conferido pela própria pasta
                await Task.Run(() =>
                {
                    try { process?.WaitForExit(60000); }
                    catch { System.Threading.Thread.Sleep(3000); } // sem acesso ao processo elevado: dá um tempo
                });
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (File.Exists(manifest))
                {
                    VsShellUtilities.ShowMessageBox(this,
                        "A remoção não foi concluída (a extensão continua instalada). Veja o log ou use o SqlTextCompleteSetup.exe.",
                        "SQL Text Complete", OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                    return;
                }

                // removida de fato: devolve o IntelliSense nativo, se foi a extensão que o desligou
                if (SettingsProvider.TryReadForUpdate(out var data) && data.ManageNativeIntelliSense == true)
                {
                    NativeIntelliSense.TrySet(SqlServices.Current?.UnifiedSettings ?? NativeIntelliSense.Resolve(null), true);
                    data.ManageNativeIntelliSense = null; // numa reinstalação, vale de novo a opção do instalador
                    SettingsProvider.Save(data);
                }
                VsShellUtilities.ShowMessageBox(this,
                    "SQL Text Complete removido. Feche e abra o SSMS para concluir.",
                    "SQL Text Complete", OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            });
        }

        private static EventHandler Safe(Action action) => (s, e) =>
        {
            try { action(); }
            catch (Exception ex) { Log.Error("Menu", ex); }
        };

        private void OnToggle()
        {
            if (!SettingsProvider.TryReadForUpdate(out var data))
            {
                Status("SQL Text Complete: settings.json inválido. Corrija o arquivo (menu Configurações...) e tente de novo.");
                return;
            }
            data.Enabled = !data.Enabled;
            SettingsProvider.Save(data);

            // pausado: devolve o IntelliSense nativo (nunca fica sem nenhum dos dois); ativado: desliga de novo
            bool nativeChanged = data.ManageNativeIntelliSense == true &&
                                 NativeIntelliSense.TrySet(SqlServices.Current?.UnifiedSettings ?? NativeIntelliSense.Resolve(null), !data.Enabled);
            Status((data.Enabled ? "SQL Text Complete ativado." : "SQL Text Complete pausado.") +
                   (nativeChanged ? (data.Enabled ? " IntelliSense nativo desativado." : " IntelliSense nativo reativado.") : ""));
        }

        private void OnReload()
        {
            var services = SqlServices.Current;
            services?.Metadata.Clear();
            Status("SQL Text Complete: metadados serão recarregados na próxima sugestão.");
        }

        private void OnOpenSettings()
        {
            SettingsProvider.EnsureExists();
            VsShellUtilities.OpenDocument(this, SettingsProvider.FilePath);
        }

        private void OnOpenLog()
        {
            if (!File.Exists(Log.FilePath))
            {
                Status("SQL Text Complete: ainda não há log (nenhum erro registrado).");
                return;
            }
            VsShellUtilities.OpenDocument(this, Log.FilePath);
        }

        private void Status(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (GetService(typeof(SVsStatusbar)) is IVsStatusbar bar)
                bar.SetText(text);
        }
    }
}
