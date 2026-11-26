using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.VisualStudio.Shell;
using UnifiedSettings = Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace SqlTextComplete.Ssms.Infrastructure
{
    /// <summary>Opções gravadas pelo instalador na pasta da extensão (vale para todos os usuários da máquina).</summary>
    [DataContract]
    internal sealed class InstallOptions
    {
        public const string FileName = "install-options.json";

        [DataMember(Name = "disableNativeIntelliSense")] public bool DisableNativeIntelliSense { get; set; }

        public static InstallOptions Read()
        {
            try
            {
                var dir = Path.GetDirectoryName(typeof(InstallOptions).Assembly.Location);
                var path = Path.Combine(dir, FileName);
                if (!File.Exists(path) || new FileInfo(path).Length > 64 * 1024) return null;
                using (var fs = File.OpenRead(path))
                    return (InstallOptions)new DataContractJsonSerializer(typeof(InstallOptions)).ReadObject(fs);
            }
            catch (Exception ex)
            {
                Log.Error("Ler " + FileName, ex);
                return null;
            }
        }
    }

    /// <summary>
    /// Liga/desliga o IntelliSense nativo de T-SQL do SSMS pela API oficial de configurações (Unified Settings),
    /// exatamente a opção de Ferramentas &gt; Opções &gt; Editor de Texto &gt; Transact-SQL &gt; IntelliSense.
    /// </summary>
    internal static class NativeIntelliSense
    {
        public const string Moniker = "languages.sql.intelliSense.enableIntellisense";
        private static bool _firstRunDone;

        /// <summary>Gerenciador de configurações do SSMS (MEF ou serviço global); null se indisponível.</summary>
        public static UnifiedSettings.ISettingsManager Resolve(UnifiedSettings.ISettingsManager fromMef)
        {
            if (fromMef != null) return fromMef;
            try
            {
                var serviceType = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => { try { return a.GetType("Microsoft.VisualStudio.Shell.Interop.SVsUnifiedSettingsManager", false); } catch { return null; } })
                    .FirstOrDefault(t => t != null);
                return serviceType == null ? null : ServiceProvider.GlobalProvider.GetService(serviceType) as UnifiedSettings.ISettingsManager;
            }
            catch { return null; }
        }

        /// <summary>Altera a opção nativa. Retorna false se não foi possível (o motivo vai para o log).</summary>
        public static bool TrySet(UnifiedSettings.ISettingsManager manager, bool enabled)
        {
            if (manager == null)
            {
                Log.Info("API de configurações do SSMS indisponível; altere o IntelliSense nativo manualmente em Ferramentas > Opções.");
                return false;
            }
            try
            {
                var writer = manager.GetWriter("SqlTextComplete");
                var change = writer.EnqueueChange(Moniker, enabled);
                var commit = writer.RequestCommit(enabled
                    ? "SQL Text Complete: reativa o IntelliSense nativo de T-SQL"
                    : "SQL Text Complete: desativa o IntelliSense nativo de T-SQL");
                Log.Info($"IntelliSense nativo {(enabled ? "reativado" : "desativado")} ({change}; {commit}).");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Alterar IntelliSense nativo", ex);
                return false;
            }
        }

        /// <summary>
        /// Primeira execução por usuário: aplica a escolha do instalador uma única vez. Depois disso, a extensão só mexe
        /// na opção ao pausar/ativar/desinstalar, e só se "manageNativeIntelliSense" for true.
        /// </summary>
        public static void ApplyFirstRun(UnifiedSettings.ISettingsManager manager)
        {
            if (_firstRunDone) return;
            _firstRunDone = true;
            try
            {
                if (!SettingsProvider.TryReadForUpdate(out var data)) return; // arquivo inválido: não mexe em nada
                if (data.ManageNativeIntelliSense != null) return;               // já decidido para este usuário

                var install = InstallOptions.Read();
                bool wantDisable = install?.DisableNativeIntelliSense == true;

                if (wantDisable && data.Enabled)
                {
                    // só registra a decisão se a troca funcionou; senão tenta de novo na próxima sessão
                    if (!TrySet(manager, enabled: false))
                        return;
                }
                data.ManageNativeIntelliSense = wantDisable;
                SettingsProvider.Save(data);
            }
            catch (Exception ex)
            {
                Log.Error("Primeira execução (IntelliSense nativo)", ex);
            }
        }
    }
}
