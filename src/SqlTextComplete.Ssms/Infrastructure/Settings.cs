using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using SqlTextComplete.Core.Catalog;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Formatting;

namespace SqlTextComplete.Ssms.Infrastructure
{
    [DataContract]
    internal sealed class SnippetSetting
    {
        [DataMember(Name = "shortcut")] public string Shortcut { get; set; }
        [DataMember(Name = "text")] public string Text { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }
    }

    /// <summary>Configurações do usuário (%APPDATA%\SqlTextComplete\settings.json).</summary>
    [DataContract]
    internal sealed class SettingsData
    {
        [DataMember(Name = "enabled")] public bool Enabled { get; set; } = true;
        /// <summary>Upper | Lower | AsTyped</summary>
        [DataMember(Name = "keywordCase")] public string KeywordCase { get; set; } = "Upper";
        [DataMember(Name = "uppercaseKeywordsWhileTyping")] public bool UppercaseKeywordsWhileTyping { get; set; } = true;
        [DataMember(Name = "autoAlias")] public bool AutoAlias { get; set; } = true;
        [DataMember(Name = "alwaysQualifyWithSchema")] public bool AlwaysQualifyWithSchema { get; set; } = false;
        [DataMember(Name = "expandStarOnTab")] public bool ExpandStarOnTab { get; set; } = true;
        [DataMember(Name = "loadDatabaseMetadata")] public bool LoadDatabaseMetadata { get; set; } = true;
        [DataMember(Name = "metadataCacheSeconds")] public int MetadataCacheSeconds { get; set; } = 180;
        [DataMember(Name = "formatter")] public bool Formatter { get; set; } = true;
        [DataMember(Name = "indentSize")] public int IndentSize { get; set; } = 4;
        [DataMember(Name = "useTabs")] public bool UseTabs { get; set; } = false;
        [DataMember(Name = "selectColumnsOnNewLines")] public bool SelectColumnsOnNewLines { get; set; } = true;
        [DataMember(Name = "snippets")] public List<SnippetSetting> Snippets { get; set; } = new List<SnippetSetting>();

        /// <summary>
        /// A extensão controla o IntelliSense nativo do SSMS (desliga quando ativa; religa ao pausar ou desinstalar)?
        /// null = ainda não decidido: na primeira execução vale a opção escolhida no instalador.
        /// </summary>
        [DataMember(Name = "manageNativeIntelliSense", EmitDefaultValue = false)] public bool? ManageNativeIntelliSense { get; set; }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext c)
        {
            // DataContractJsonSerializer não roda inicializadores: aplica os padrões antes de ler
            Enabled = true; KeywordCase = "Upper"; UppercaseKeywordsWhileTyping = true; AutoAlias = true;
            ExpandStarOnTab = true; LoadDatabaseMetadata = true; MetadataCacheSeconds = 180; Formatter = true;
            IndentSize = 4; SelectColumnsOnNewLines = true; Snippets = new List<SnippetSetting>();
        }

        public KeywordCase ParsedKeywordCase =>
            Enum.TryParse(KeywordCase, true, out KeywordCase k) ? k : Core.Completion.KeywordCase.Upper;

        public CompletionOptions ToCompletionOptions()
        {
            var o = new CompletionOptions
            {
                KeywordCase = ParsedKeywordCase,
                AutoAlias = AutoAlias,
                AlwaysQualifyWithSchema = AlwaysQualifyWithSchema,
            };
            if (Snippets != null)
                foreach (var s in Snippets)
                    if (!string.IsNullOrWhiteSpace(s?.Shortcut) && s.Text != null)
                        o.ExtraSnippets.Add(new SqlSnippet(s.Shortcut.Trim(), s.Text, s.Description ?? s.Shortcut));
            return o;
        }

        public FormatOptions ToFormatOptions() => new FormatOptions
        {
            IndentSize = IndentSize < 1 || IndentSize > 16 ? 4 : IndentSize,
            UseTabs = UseTabs,
            KeywordCase = ParsedKeywordCase,
            SelectColumnsOnNewLines = SelectColumnsOnNewLines,
        };
    }

    /// <summary>Lê o settings.json (cria com os padrões se não existir) e relê quando o arquivo muda.</summary>
    internal sealed class SettingsProvider
    {
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SqlTextComplete");

        private readonly object _gate = new object();
        private SettingsData _current = new SettingsData();
        private DateTime _lastWrite = DateTime.MinValue;
        private DateTime _lastCheck = DateTime.MinValue;

        public static string FilePath => Path.Combine(Dir, "settings.json");

        public SettingsData Current
        {
            get
            {
                lock (_gate)
                {
                    if ((DateTime.UtcNow - _lastCheck).TotalSeconds >= 3)
                    {
                        _lastCheck = DateTime.UtcNow;
                        Reload();
                    }
                    return _current;
                }
            }
        }

        private void Reload()
        {
            try
            {
                var path = FilePath;
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Dir);
                    File.WriteAllText(path, Serialize(new SettingsData()), Encoding.UTF8);
                }
                var write = File.GetLastWriteTimeUtc(path);
                if (write == _lastWrite)
                    return;
                _lastWrite = write;

                var fi = new FileInfo(path);
                if (fi.Length > 512 * 1024)
                {
                    Log.Info("settings.json ignorado: arquivo grande demais.");
                    return;
                }
                using (var fs = File.OpenRead(path))
                {
                    var ser = new DataContractJsonSerializer(typeof(SettingsData));
                    _current = (SettingsData)ser.ReadObject(fs) ?? new SettingsData();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao ler settings.json (usando padrões)", ex);
                _current = new SettingsData();
            }
        }

        /// <summary>Cria o settings.json com os padrões, se ainda não existir.</summary>
        public static void EnsureExists()
        {
            if (File.Exists(FilePath)) return;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, Serialize(new SettingsData()), Encoding.UTF8);
        }

        /// <summary>Lê o arquivo agora (sem cache), só para consulta. Em caso de erro, devolve os padrões.</summary>
        public static SettingsData ReadFromDisk() =>
            TryReadForUpdate(out var data) ? data : new SettingsData();

        /// <summary>
        /// Lê para depois gravar. Retorna false se o arquivo existe mas não pôde ser lido (JSON inválido, grande demais):
        /// nesse caso o chamador NÃO deve gravar, senão as configurações do usuário seriam trocadas pelos padrões.
        /// </summary>
        public static bool TryReadForUpdate(out SettingsData data)
        {
            data = null;
            try
            {
                EnsureExists();
                if (new FileInfo(FilePath).Length > 512 * 1024)
                {
                    Log.Info("settings.json grande demais; não foi alterado.");
                    return false;
                }
                using (var fs = File.OpenRead(FilePath))
                    data = (SettingsData)new DataContractJsonSerializer(typeof(SettingsData)).ReadObject(fs);
                return data != null;
            }
            catch (Exception ex)
            {
                Log.Error("settings.json inválido (não foi alterado; corrija o arquivo)", ex);
                data = null;
                return false;
            }
        }

        /// <summary>Grava as configurações (usado pelo menu Ativar/Pausar). A extensão relê o arquivo sozinha.</summary>
        public static void Save(SettingsData data)
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Serialize(data), Encoding.UTF8);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        private static string Serialize(SettingsData data)
        {
            using (var ms = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, ownsStream: false, indent: true))
                    new DataContractJsonSerializer(typeof(SettingsData)).WriteObject(writer, data);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }
}
