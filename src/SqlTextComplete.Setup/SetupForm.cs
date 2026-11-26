using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace SqlTextComplete.Setup
{
    internal sealed class SetupForm : Form
    {
        private readonly Options _opts;
        private readonly Label _ssmsLabel = new Label { AutoSize = true, MaximumSize = new Size(560, 0) };
        private readonly Label _statusLabel = new Label { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
        private readonly TextBox _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 150, Dock = DockStyle.Fill };
        private readonly CheckBox _disableNative = new CheckBox
        {
            Text = "Desativar o IntelliSense nativo do SSMS (recomendado: evita duas listas de sugestões)",
            Checked = true,
            AutoSize = true,
        };
        private readonly Button _install = new Button { Text = "Instalar", AutoSize = true };
        private readonly Button _remove = new Button { Text = "Remover", AutoSize = true };
        private readonly Button _browse = new Button { Text = "Procurar SSMS...", AutoSize = true };
        private readonly Button _close = new Button { Text = "Fechar", AutoSize = true, DialogResult = DialogResult.Cancel };

        public SetupForm(Options opts)
        {
            _opts = opts;
            Text = "SQL Text Complete — Instalação";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 400);
            CancelButton = _close;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

            var title = new Label
            {
                Text = "SQL Text Complete " + SafePayloadVersion(),
                AutoSize = true,
                Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 13f, FontStyle.Bold),
            };
            var desc = new Label
            {
                Text = "Completação de código, snippets e formatação de T-SQL para o SQL Server Management Studio 22.",
                AutoSize = true,
                MaximumSize = new Size(560, 0),
            };

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill };
            buttons.Controls.AddRange(new Control[] { _install, _remove, _browse, _close });

            _disableNative.Checked = !opts.KeepNative;
            _disableNative.CheckedChanged += (s, e) => _opts.KeepNative = !_disableNative.Checked;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 7 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(title);
            layout.Controls.Add(desc);
            layout.Controls.Add(_ssmsLabel);
            layout.Controls.Add(_statusLabel);
            layout.Controls.Add(_disableNative);
            layout.Controls.Add(_log);
            layout.Controls.Add(buttons);
            Controls.Add(layout);

            _install.Click += (s, e) => Run(SetupAction.Install);
            _remove.Click += (s, e) => Run(SetupAction.Uninstall);
            _browse.Click += (s, e) => Browse();
            _close.Click += (s, e) => Close();

            Shown += (s, e) =>
            {
                Refresh2();
                if (_opts.Action != SetupAction.None)
                    BeginInvoke((Action)(() => Run(_opts.Action, confirmed: true)));
            };
        }

        private static string SafePayloadVersion()
        {
            try { return Installer.PayloadVersion(); } catch { return ""; }
        }

        private System.Collections.Generic.List<string> Targets() =>
            _opts.InvalidIde != null ? new System.Collections.Generic.List<string>()
            : _opts.IdeDirs.Count > 0 ? _opts.IdeDirs : Installer.FindSsmsIdeDirs();

        private void Refresh2()
        {
            var ides = Targets();
            if (ides.Count == 0)
            {
                _ssmsLabel.Text = "SSMS 22 não encontrado. Use \"Procurar SSMS...\" para indicar a pasta de instalação.";
                _statusLabel.Text = "";
                _install.Enabled = _remove.Enabled = false;
                return;
            }
            _ssmsLabel.Text = string.Join(Environment.NewLine, ides.Select(Installer.SsmsDisplayName));
            var installed = ides.Select(Installer.InstalledVersion).FirstOrDefault(v => v != null);
            var payload = SafePayloadVersion();
            _statusLabel.Text = installed == null
                ? "Situação: não instalada"
                : "Situação: instalada (versão " + installed + ")";
            _install.Text = installed == null ? "Instalar" : (installed == payload ? "Reinstalar" : "Atualizar para " + payload);
            _install.Enabled = true;
            _remove.Enabled = installed != null;
        }

        private void Log(string s)
        {
            _log.AppendText(s + Environment.NewLine);
        }

        private void Browse()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Selecione a pasta de instalação do SSMS 22 (ex.: ...\\Microsoft SQL Server Management Studio 22)" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var p = dlg.SelectedPath;
                var candidates = new[] { p, Path.Combine(p, "Common7", "IDE") }
                    .Concat(SafeSubdirs(p).Select(d => Path.Combine(d, "Common7", "IDE")));
                var ide = candidates.FirstOrDefault(Installer.IsCompatibleIde);
                if (ide == null)
                {
                    MessageBox.Show(this, "Não encontrei um SSMS 22 nesta pasta.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _opts.IdeDirs.Clear();
                _opts.IdeDirs.Add(ide);
                _opts.InvalidIde = null;
                Refresh2();
            }
        }

        private static string[] SafeSubdirs(string p)
        {
            try { return Directory.GetDirectories(p); } catch { return new string[0]; }
        }

        private void Run(SetupAction action, bool confirmed = false)
        {
            var ides = Targets();
            if (ides.Count == 0) return;

            if (action == SetupAction.Uninstall && !confirmed &&
                MessageBox.Show(this, "Remover a extensão SQL Text Complete do SSMS?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            if (!Installer.IsAdministrator())
            {
                // pede elevação (UAC) só agora
                try
                {
                    Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, _opts.ToArgs(action))
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                    });
                    Close();
                }
                catch (Win32Exception)
                {
                    Log("Cancelado: é preciso permissão de Administrador para alterar a pasta do SSMS.");
                }
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                if (action == SetupAction.Install)
                {
                    if (Installer.IsSsmsRunning())
                    {
                        MessageBox.Show(this, "Feche o SSMS e clique em Instalar novamente.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    foreach (var ide in ides)
                        Installer.Install(ide, registerArp: !_opts.NoArp, disableNativeIntelliSense: !_opts.KeepNative, log: Log);
                    Log("");
                    Log("Pronto! Abra o SSMS e uma nova consulta.");
                    Log(_opts.KeepNative
                        ? "O IntelliSense nativo foi mantido (pode haver duas listas de sugestões)."
                        : "O IntelliSense nativo será desativado na primeira vez que você abrir uma consulta (Pausar no menu religa).");
                    Log("Menu da extensão: Ferramentas > SQL Text Complete.");
                }
                else
                {
                    foreach (var ide in ides) Installer.Uninstall(ide, unregisterArp: !_opts.NoArp, log: Log);
                    MessageBox.Show(this,
                        "SQL Text Complete removido.\n\n" +
                        "Se o IntelliSense nativo foi desativado na instalação, religue-o no SSMS em:\n" +
                        "Ferramentas > Opções > Editor de Texto > Transact-SQL > IntelliSense > Habilitar IntelliSense.",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Log("Erro: " + ex.Message);
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                Refresh2();
            }
        }
    }
}
