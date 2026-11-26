using System;
using System.ComponentModel.Composition;
using System.IO;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using SqlTextComplete.Ssms.Connection;

namespace SqlTextComplete.Ssms.Infrastructure
{
    /// <summary>Serviços compartilhados (um por processo do SSMS).</summary>
    [Export(typeof(SqlServices))]
    internal sealed class SqlServices
    {
        // Language service "SQL" do editor T-SQL do SSMS (RadLangSvc.pkgdef)
        private static readonly Guid SqlLanguageServiceId = new Guid("c4d96929-a9b0-42cc-b3e0-adac0435d7f2");
        private static readonly object IsSqlKey = new object();
        private static bool _loggedStart;

        private readonly IVsEditorAdaptersFactoryService _adapters;
        private readonly ITextDocumentFactoryService _documents;

        [ImportingConstructor]
        public SqlServices(IVsEditorAdaptersFactoryService adapters, ITextDocumentFactoryService documents,
            [Import(AllowDefault = true)] Microsoft.VisualStudio.Utilities.UnifiedSettings.ISettingsManager unifiedSettings)
        {
            _adapters = adapters;
            _documents = documents;
            _unifiedSettings = unifiedSettings;
            Settings = new SettingsProvider();
            Metadata = new MetadataService();
            Connections = new ConnectionTracker();
            Current = this;
            if (!_loggedStart)
            {
                _loggedStart = true;
                Log.Info("SQL Text Complete carregado. Configurações: " + SettingsProvider.FilePath);
            }
        }

        private readonly Microsoft.VisualStudio.Utilities.UnifiedSettings.ISettingsManager _unifiedSettings;

        /// <summary>API de configurações do SSMS (para o IntelliSense nativo); pode ser null.</summary>
        public Microsoft.VisualStudio.Utilities.UnifiedSettings.ISettingsManager UnifiedSettings =>
            NativeIntelliSense.Resolve(_unifiedSettings);

        /// <summary>Instância criada pelo MEF (null até o primeiro editor SQL ser aberto). Usada pelo menu.</summary>
        public static SqlServices Current { get; private set; }

        public SettingsProvider Settings { get; }
        public MetadataService Metadata { get; }
        public ConnectionTracker Connections { get; }

        /// <summary>Este buffer é de um editor T-SQL? (resultado positivo fica em cache no buffer)</summary>
        public bool IsSql(ITextBuffer buffer)
        {
            if (buffer == null)
                return false;
            if (buffer.Properties.TryGetProperty(IsSqlKey, out bool cached) && cached)
                return true;

            bool result = Compute(buffer);
            if (result)
                buffer.Properties[IsSqlKey] = true;
            return result;
        }

        private bool Compute(ITextBuffer buffer)
        {
            try
            {
                var ct = buffer.ContentType;
                if (ct.TypeName.IndexOf("SQL", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

                if (_documents != null && _documents.TryGetTextDocument(buffer, out var doc) &&
                    string.Equals(Path.GetExtension(doc.FilePath), ".sql", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (_adapters?.GetBufferAdapter(buffer) is IVsTextBuffer vsBuffer &&
                    vsBuffer.GetLanguageServiceID(out var langId) == 0 && langId == SqlLanguageServiceId)
                    return true;
            }
            catch (Exception ex)
            {
                Log.Error("Detecção do editor SQL", ex);
            }
            return false;
        }
    }
}
