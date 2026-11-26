using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SqlTextComplete.Setup
{
    /// <summary>
    /// SqlTextCompleteSetup.exe [/install | /uninstall] [/quiet] [/keepnative] [/ide:"...\Common7\IDE"] [/noarp]
    ///   /keepnative     não desativa o IntelliSense nativo do SSMS (por padrão, é desativado)
    ///   sem argumentos  janela de instalação
    ///   /quiet          sem janela; código de saída: 0 ok, 1 erro, 2 SSMS 22 não encontrado, 3 feche o SSMS, 5 precisa de Administrador
    ///   /ide:caminho    usa esta pasta do SSMS em vez de detectar
    ///   /noarp          não registra em "Programas e Recursos" (testes)
    /// </summary>
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [STAThread]
        private static int Main(string[] args)
        {
            var opts = Options.Parse(args);
            if (opts.Quiet)
            {
                AttachConsole(-1); // escreve no console de quem chamou, se houver
                return RunQuiet(opts);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(opts));
            return 0;
        }

        private static int RunQuiet(Options o)
        {
            void Log(string s) => Console.WriteLine(s);
            try
            {
                if (o.InvalidIde != null) { Log("Pasta não é de um SSMS 22: " + o.InvalidIde); return 2; }
                var ides = o.IdeDirs.Count > 0 ? o.IdeDirs : Installer.FindSsmsIdeDirs();
                if (ides.Count == 0) { Log("SSMS 22 não encontrado."); return 2; }
                bool arp = !o.NoArp && Installer.IsAdministrator();

                if (o.Action == SetupAction.Uninstall)
                {
                    foreach (var ide in ides) Installer.Uninstall(ide, arp, Log);
                    return 0;
                }

                if (Installer.IsSsmsRunning()) { Log("Feche o SSMS antes de instalar."); return 3; }
                foreach (var ide in ides) Installer.Install(ide, arp, !o.KeepNative, Log);
                return 0;
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Acesso negado (execute como Administrador): " + ex.Message);
                return 5;
            }
            catch (Exception ex)
            {
                Log("Erro: " + ex.Message);
                return 1;
            }
        }
    }

    internal enum SetupAction { None, Install, Uninstall }

    internal sealed class Options
    {
        public SetupAction Action;
        public bool Quiet;
        public bool NoArp;
        /// <summary>/keepnative: não desativar o IntelliSense nativo do SSMS.</summary>
        public bool KeepNative;
        /// <summary>Pasta passada em /ide: que não é um SSMS 22 válido (null = nenhuma).</summary>
        public string InvalidIde;
        public List<string> IdeDirs = new List<string>();

        public static Options Parse(string[] args)
        {
            var o = new Options();
            foreach (var raw in args)
            {
                var a = raw.Trim();
                if (a.Equals("/install", StringComparison.OrdinalIgnoreCase)) o.Action = SetupAction.Install;
                else if (a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)) o.Action = SetupAction.Uninstall;
                else if (a.Equals("/quiet", StringComparison.OrdinalIgnoreCase)) o.Quiet = true;
                else if (a.Equals("/noarp", StringComparison.OrdinalIgnoreCase)) o.NoArp = true;
                else if (a.Equals("/keepnative", StringComparison.OrdinalIgnoreCase)) o.KeepNative = true;
                else if (a.StartsWith("/ide:", StringComparison.OrdinalIgnoreCase))
                {
                    // pasta indicada explicitamente: se for inválida, NÃO cai na detecção automática
                    var p = a.Substring(5).Trim('"');
                    if (Installer.IsCompatibleIde(p)) o.IdeDirs.Add(p);
                    else o.InvalidIde = p;
                }
            }
            if (o.Quiet && o.Action == SetupAction.None) o.Action = SetupAction.Install;
            return o;
        }

        public string ToArgs(SetupAction action) =>
            (action == SetupAction.Uninstall ? "/uninstall" : "/install") +
            (KeepNative ? " /keepnative" : "") +
            string.Concat(IdeDirs.Select(d => " \"/ide:" + d + "\""));
    }
}
