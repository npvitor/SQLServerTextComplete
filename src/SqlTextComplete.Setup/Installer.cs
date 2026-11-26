using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SqlTextComplete.Setup
{
    /// <summary>
    /// Instala/remove a extensão. Escreve SOMENTE em &lt;SSMS&gt;\Common7\IDE\Extensions\SqlTextComplete e na entrada
    /// de "Programas e Recursos". Remove somente a pasta que contém o manifesto com o Id desta extensão.
    /// </summary>
    internal static class Installer
    {
        public const string ExtensionId = "SqlTextComplete.7f3c2a51-9d4e-4b8a-a6c1-3e5f0d2b9c47";
        public const string FolderName = "SqlTextComplete";
        public const string SetupExeName = "SqlTextCompleteSetup.exe";
        private const string ArpKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SqlTextComplete";
        private const string PayloadPrefix = "payload/";
        private const int MoveFileDelayUntilReboot = 4;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        public static bool IsAdministrator()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static bool IsSsmsRunning() => Process.GetProcessesByName("SSMS").Length > 0;

        // ---------------- SSMS ----------------

        /// <summary>Pastas Common7\IDE de SSMS compatíveis (shell do VS 18 = SSMS 22 ou superior).</summary>
        public static List<string> FindSsmsIdeDirs()
        {
            var result = new List<string>();
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetEnvironmentVariable("ProgramW6432"),
            }.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var ssms in SafeDirs(root, "Microsoft SQL Server Management Studio *"))
                    foreach (var channel in SafeDirs(ssms, "*"))
                    {
                        var ide = Path.Combine(channel, "Common7", "IDE");
                        if (IsCompatibleIde(ide) && !result.Contains(ide, StringComparer.OrdinalIgnoreCase))
                            result.Add(ide);
                    }
            }
            return result;
        }

        private static IEnumerable<string> SafeDirs(string path, string pattern)
        {
            try { return Directory.GetDirectories(path, pattern); }
            catch { return Array.Empty<string>(); }
        }

        /// <summary>Tem SSMS.exe e o editor do VS 18 (SSMS 22+)?</summary>
        public static bool IsCompatibleIde(string ideDir)
        {
            try
            {
                if (string.IsNullOrEmpty(ideDir) || !File.Exists(Path.Combine(ideDir, "SSMS.exe"))) return false;
                var editor = Path.Combine(ideDir, "CommonExtensions", "Microsoft", "Editor", "Microsoft.VisualStudio.Text.Data.dll");
                if (!File.Exists(editor)) return false;
                return FileVersionInfo.GetVersionInfo(editor).FileMajorPart >= 18;
            }
            catch { return false; }
        }

        public static string SsmsDisplayName(string ideDir)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(Path.Combine(ideDir, "SSMS.exe"));
                return $"SSMS {v.ProductMajorPart}.{v.ProductMinorPart} — {ideDir}";
            }
            catch { return ideDir; }
        }

        public static string ExtensionDir(string ideDir) => Path.Combine(ideDir, "Extensions", FolderName);

        // ---------------- versões ----------------

        public static string PayloadVersion()
        {
            using (var s = OpenPayload("extension.vsixmanifest"))
                return ReadManifestVersion(XDocument.Load(s));
        }

        /// <summary>Versão instalada nesta pasta do SSMS, ou null.</summary>
        public static string InstalledVersion(string ideDir)
        {
            foreach (var dir in OurExtensionDirs(ideDir))
            {
                var manifest = Path.Combine(dir, "extension.vsixmanifest");
                try
                {
                    if (File.Exists(manifest)) return ReadManifestVersion(XDocument.Load(manifest));
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// Pastas desta extensão: "SqlTextComplete" e "SqlTextComplete-*" (reinstalação feita enquanto a remoção anterior
        /// ainda aguardava a reinicialização). Só entram pastas com o NOSSO manifesto ou sobras sem manifesto com a nossa DLL.
        /// </summary>
        public static List<string> OurExtensionDirs(string ideDir)
        {
            var list = new List<string>();
            foreach (var d in SafeDirs(Path.Combine(ideDir, "Extensions"), FolderName + "*"))
            {
                var name = Path.GetFileName(d);
                if (!name.Equals(FolderName, StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith(FolderName + "-", StringComparison.OrdinalIgnoreCase))
                    continue;
                var manifest = Path.Combine(d, "extension.vsixmanifest");
                if (File.Exists(manifest) ? IsOurManifestFile(manifest) : File.Exists(Path.Combine(d, "SqlTextComplete.dll")))
                    list.Add(d);
            }
            return list;
        }

        private static bool IsOurManifestFile(string path)
        {
            try { return IsOurManifest(XDocument.Load(path)); }
            catch { return false; }
        }

        /// <summary>
        /// Há exclusão agendada para a reinicialização (PendingFileRenameOperations) nesta pasta? Só LEITURA:
        /// essa lista também tem operações do Windows Update e nunca é alterada aqui.
        /// </summary>
        private static bool HasPendingDelete(string dir)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
                {
                    if (!(k?.GetValue("PendingFileRenameOperations") is string[] ops)) return false;
                    var full = Path.GetFullPath(dir).TrimEnd('\\');
                    return ops.Any(o =>
                    {
                        var p = o.StartsWith(@"\??\", StringComparison.Ordinal) ? o.Substring(4) : o;
                        return p.Equals(full, StringComparison.OrdinalIgnoreCase) ||
                               p.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase);
                    });
                }
            }
            catch { return false; }
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static XElement Identity(XDocument doc) =>
            doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");

        private static bool IsOurManifest(XDocument doc) =>
            string.Equals((string)Identity(doc)?.Attribute("Id"), ExtensionId, StringComparison.Ordinal);

        private static string ReadManifestVersion(XDocument doc) => (string)Identity(doc)?.Attribute("Version");

        // ---------------- instalar ----------------

        private static Stream OpenPayload(string name) =>
            Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadPrefix + name)
            ?? throw new InvalidOperationException("Arquivo da extensão ausente no instalador: " + name);

        private static IEnumerable<string> PayloadFiles() =>
            Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(n => n.StartsWith(PayloadPrefix, StringComparison.Ordinal))
                .Select(n => n.Substring(PayloadPrefix.Length));

        /// <param name="disableNativeIntelliSense">
        /// Grava a opção para a extensão desligar o IntelliSense nativo na primeira vez que cada usuário abrir o SSMS
        /// (a configuração é por usuário; quem altera é a própria extensão, pela API do SSMS).
        /// </param>
        public static void Install(string ideDir, bool registerArp, bool disableNativeIntelliSense, Action<string> log)
        {
            if (!IsCompatibleIde(ideDir))
                throw new InvalidOperationException("Pasta não é de um SSMS 22 ou superior: " + ideDir);

            var target = ExtensionDir(ideDir);
            if (HasPendingDelete(target))
            {
                // a remoção anterior (com o SSMS aberto) agendou a exclusão desta pasta para a reinicialização:
                // instalar nela faria o Windows apagar a instalação nova. Usa outra pasta.
                target = target + "-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                log("A remoção anterior só termina ao reiniciar o Windows; instalando em " + target);
            }

            // outras instalações desta extensão (pastas anteriores): desliga, para só uma ser carregada
            foreach (var other in OurExtensionDirs(ideDir))
                if (!SamePath(other, target))
                    RemoveFolder(ideDir, other, log);

            Directory.CreateDirectory(target);

            foreach (var name in PayloadFiles())
            {
                var dest = Path.Combine(target, name);
                using (var src = OpenPayload(name))
                using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                    src.CopyTo(dst);
                log("  " + name);
            }

            File.WriteAllText(Path.Combine(target, "install-options.json"),
                "{ \"disableNativeIntelliSense\": " + (disableNativeIntelliSense ? "true" : "false") + " }");
            log("  install-options.json (desativar IntelliSense nativo: " + (disableNativeIntelliSense ? "sim" : "não") + ")");

            // o próprio instalador fica junto, para o item "Desinstalar..." do menu
            var self = Assembly.GetExecutingAssembly().Location;
            var selfDest = Path.Combine(target, SetupExeName);
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(selfDest), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(self, selfDest, overwrite: true);
                log("  " + SetupExeName);
            }

            TouchConfigurationChanged(ideDir);
            if (registerArp) RegisterArp(target, selfDest);
            log("Instalado em " + target);
        }

        // ---------------- remover ----------------

        /// <summary>
        /// Remove a extensão. Com o SSMS aberto, a DLL está em uso: apaga primeiro o manifesto e o registro do menu
        /// (o SSMS deixa de carregar a extensão na próxima abertura) e agenda o restante para a reinicialização.
        /// Retorna true se ficou algo agendado para a reinicialização.
        /// </summary>
        public static bool Uninstall(string ideDir, bool unregisterArp, Action<string> log)
        {
            var dirs = OurExtensionDirs(ideDir);
            if (dirs.Count == 0)
            {
                log("Não instalada em " + ideDir);
                if (unregisterArp) UnregisterArp();
                return false;
            }

            bool pending = false;
            foreach (var dir in dirs)
                pending |= RemoveFolder(ideDir, dir, log);

            if (unregisterArp) UnregisterArp();
            log(pending
                ? "Removida. Reinicie o SSMS; os arquivos em uso serão apagados na próxima reinicialização do Windows."
                : "Removida de " + ideDir);
            log(NativeIntelliSenseHint);
            return pending;
        }

        /// <summary>
        /// A opção do IntelliSense nativo é por usuário e fica nas configurações do SSMS (sem API fora dele): só a remoção
        /// pelo menu do SSMS consegue religá-la automaticamente.
        /// </summary>
        public const string NativeIntelliSenseHint =
            "IntelliSense nativo: se ele foi desativado na instalação, religue em Ferramentas > Opções > Editor de Texto > " +
            "Transact-SQL > IntelliSense > Habilitar IntelliSense (a remoção pelo menu do SSMS faz isso sozinha).";

        /// <summary>Remove uma pasta desta extensão. Retorna true se algo ficou agendado para a reinicialização.</summary>
        private static bool RemoveFolder(string ideDir, string target, Action<string> log)
        {
            var manifest = Path.Combine(target, "extension.vsixmanifest");
            if (File.Exists(manifest))
            {
                XDocument doc;
                try { doc = XDocument.Load(manifest); }
                catch (Exception ex) { throw new InvalidOperationException("Manifesto ilegível; nada foi removido.", ex); }
                if (!IsOurManifest(doc))
                    throw new InvalidOperationException("A pasta '" + target + "' não pertence a esta extensão; nada foi removido.");
            }

            bool pending = false;
            // 1) o que faz o SSMS carregar a extensão
            foreach (var f in new[] { "extension.vsixmanifest", "SqlTextComplete.pkgdef" })
                pending |= DeleteOrSchedule(Path.Combine(target, f), log);
            TouchConfigurationChanged(ideDir);

            // 2) o restante (DLL e este .exe podem estar em uso)
            foreach (var f in Directory.GetFiles(target))
                pending |= DeleteOrSchedule(f, log);
            try { Directory.Delete(target, recursive: false); }
            catch
            {
                MoveFileEx(target, null, MoveFileDelayUntilReboot);
                pending = true;
            }
            return pending;
        }

        private static bool DeleteOrSchedule(string path, Action<string> log)
        {
            if (!File.Exists(path)) return false;
            try
            {
                File.Delete(path);
                log("  apagado " + Path.GetFileName(path));
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (MoveFileEx(path, null, MoveFileDelayUntilReboot))
                {
                    log("  em uso, apagado na reinicialização: " + Path.GetFileName(path));
                    return true;
                }
                throw;
            }
        }

        /// <summary>Faz o SSMS reconstruir o cache de extensões/menus na próxima abertura.</summary>
        private static void TouchConfigurationChanged(string ideDir)
        {
            var flag = Path.Combine(ideDir, "Extensions", "extensions.configurationchanged");
            if (File.Exists(flag)) File.SetLastWriteTimeUtc(flag, DateTime.UtcNow);
            else File.WriteAllText(flag, string.Empty);
        }

        // ---------------- Programas e Recursos ----------------

        private static void RegisterArp(string installDir, string setupExe)
        {
            using (var k = Registry.LocalMachine.CreateSubKey(ArpKey))
            {
                if (k == null) return;
                k.SetValue("DisplayName", "SQL Text Complete (extensão do SSMS)");
                k.SetValue("DisplayVersion", PayloadVersion() ?? "");
                k.SetValue("Publisher", "SQL Text Complete contributors");
                k.SetValue("InstallLocation", installDir);
                k.SetValue("DisplayIcon", setupExe);
                k.SetValue("UninstallString", "\"" + setupExe + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + setupExe + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                long kb = Directory.GetFiles(installDir).Sum(f => new FileInfo(f).Length) / 1024;
                k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
            }
        }

        private static void UnregisterArp()
        {
            try { Registry.LocalMachine.DeleteSubKeyTree(ArpKey, throwOnMissingSubKey: false); }
            catch { }
        }
    }
}
