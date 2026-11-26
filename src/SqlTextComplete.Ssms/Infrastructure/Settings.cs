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
