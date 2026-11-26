using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Ssms.Infrastructure;

namespace SqlTextComplete.Ssms.Connection
{
    /// <summary>
    /// Cache de metadados por servidor+login+banco. Carrega em segundo plano; quando expira, continua servindo a
    /// versão antiga enquanto recarrega (stale-while-revalidate). Falhas são reavaliadas após 30 s.
    /// </summary>
    internal sealed class MetadataService
    {
        private static readonly TimeSpan FailureRetry = TimeSpan.FromSeconds(30);

        private sealed class Entry<T> where T : class
        {
            public readonly object Gate = new object();
            public Task<T> Task;
            public T Last;
            public DateTime StartedUtc;
        }

        private readonly ConcurrentDictionary<string, Entry<DatabaseMetadata>> _dbs = new ConcurrentDictionary<string, Entry<DatabaseMetadata>>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Entry<List<string>>> _servers = new ConcurrentDictionary<string, Entry<List<string>>>(StringComparer.OrdinalIgnoreCase);

        public int CacheSeconds { get; set; } = 180;

        /// <summary>
        /// Descarta o cache de metadados (menu "Recarregar metadados" / Ctrl+Shift+R). A lista de bancos não é apagada:
        /// fica marcada como vencida e é recarregada em segundo plano, então "USE x" continua validado sem pausa.
        /// </summary>
        public void Clear()
        {
            _dbs.Clear();
            foreach (var e in _servers.Values)
                lock (e.Gate) e.StartedUtc = DateTime.MinValue;
        }

        public DatabaseMetadata GetDatabase(ConnectionDescriptor conn, string database, int waitMs)
        {
            if (conn == null) return null;
            var key = conn.Key + "|" + (database ?? "");
            var entry = _dbs.GetOrAdd(key, _ => new Entry<DatabaseMetadata>());
            return Get(entry, () => MetadataLoader.Load(conn, database), waitMs, "metadados de " + (database ?? "(padrão)"));
        }

        public IReadOnlyList<string> GetDatabaseNames(ConnectionDescriptor conn, int waitMs)
        {
            if (conn == null) return Array.Empty<string>();
            var entry = _servers.GetOrAdd(conn.Key, _ => new Entry<List<string>>());
            return Get(entry, () => MetadataLoader.LoadDatabaseNames(conn), waitMs, "lista de bancos") ?? (IReadOnlyList<string>)Array.Empty<string>();
        }

        private T Get<T>(Entry<T> e, Func<T> load, int waitMs, string what) where T : class
        {
            Task<T> task;
            lock (e.Gate)
            {
                var age = DateTime.UtcNow - e.StartedUtc;
                bool failed = e.Task != null && e.Task.IsCompleted && (e.Task.IsFaulted || e.Task.Result == null);
                bool expired = e.Task != null && e.Task.IsCompleted && age > TimeSpan.FromSeconds(Math.Max(10, CacheSeconds));
                if (e.Task == null || (failed && age > FailureRetry) || (!failed && expired))
                {
                    e.StartedUtc = DateTime.UtcNow;
                    e.Task = Task.Run(() =>
                    {
                        try
                        {
                            var result = load();
                            lock (e.Gate) e.Last = result;
                            return result;
                        }
                        catch (Exception ex)
                        {
                            Log.Error("Falha ao carregar " + what, ex);
                            return null;
                        }
                    });
                }
                if (e.Last != null)
                    return e.Last; // serve o cache (mesmo antigo) sem esperar
                task = e.Task;
            }

            if (waitMs > 0)
            {
                try { task.Wait(waitMs); } catch { }
            }
            return task.IsCompleted && !task.IsFaulted ? task.Result : null;
        }

        /// <summary>Colunas de objetos de sistema (sys.*), carregadas sob demanda e guardadas no próprio objeto.</summary>
        public IReadOnlyList<ColumnInfo> EnsureSystemColumns(ConnectionDescriptor conn, DatabaseMetadata db, DbObject obj)
        {
            if (obj.Columns != null) return obj.Columns;
            if (conn == null || !obj.HasColumns) return Array.Empty<ColumnInfo>();
            try
            {
                var cols = MetadataLoader.LoadSystemColumns(conn, db.DatabaseName, obj.ObjectId);
                obj.Columns = cols;
                return cols;
            }
            catch (Exception ex)
            {
                Log.Error("Colunas de " + obj.FullName, ex);
                obj.Columns = Array.Empty<ColumnInfo>();
                return obj.Columns;
            }
        }
    }

    /// <summary>
    /// Visão do cache para um pedido de completação (banco atual + tempos máximos de espera).
    /// SEGURANÇA: nomes de banco vindos do texto do script (USE x, x.dbo.T) só são usados se existirem na lista de
    /// bancos do próprio servidor. Assim um .sql não confiável não consegue injetar parâmetros de conexão.
    /// </summary>
    internal sealed class RequestMetadataProvider : IMetadataProvider
    {
        private readonly MetadataService _service;
        private readonly ConnectionDescriptor _conn;
        private readonly int _waitMs;

        // "USE x" do script ainda não pôde ser validado (lista de bancos não carregada): até validar, nenhum metadado
        // é usado. Melhor sugerir só palavras-chave do que colunas do banco errado.
        private bool _currentUnvalidated;

        private enum Resolution { Valid, Invalid, Unknown }

        /// <param name="scriptDatabase">Banco indicado por "USE" no script (pode ser null); validado contra o servidor.</param>
        public RequestMetadataProvider(MetadataService service, ConnectionDescriptor conn, string scriptDatabase, int waitMs)
        {
            _service = service;
            _conn = conn;
            _waitMs = waitMs;
            if (string.IsNullOrEmpty(scriptDatabase))
            {
                CurrentDatabase = conn.Database;
                return;
            }
            switch (Canonical(scriptDatabase, out var canonical))
            {
                case Resolution.Valid:
                    CurrentDatabase = canonical;
                    break;
                case Resolution.Unknown:
                    CurrentDatabase = scriptDatabase;
                    _currentUnvalidated = true;
                    break;
                default: // banco inexistente/inacessível: fica o da janela
                    CurrentDatabase = conn.Database;
                    break;
            }
        }

        public string CurrentDatabase { get; private set; }

        /// <summary>Nome do banco como o servidor o conhece. Unknown = a lista de bancos ainda não está disponível.</summary>
        private Resolution Canonical(string name, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrEmpty(name))
                return Resolution.Invalid;
            if (string.Equals(name, _conn.Database, StringComparison.OrdinalIgnoreCase))
            {
                canonical = _conn.Database;
                return Resolution.Valid;
            }
            if (!ConnectionDescriptor.IsPlausibleDatabaseName(name))
                return Resolution.Invalid;
            var names = GetDatabaseNames();
            if (names.Count == 0)
                return Resolution.Unknown;
            canonical = names.FirstOrDefault(d => string.Equals(d, name, StringComparison.OrdinalIgnoreCase));
            return canonical != null ? Resolution.Valid : Resolution.Invalid;
        }

        public DatabaseMetadata GetDatabase(string name)
        {
            if (name == null || string.Equals(name, CurrentDatabase, StringComparison.OrdinalIgnoreCase))
            {
                if (_currentUnvalidated)
                {
                    if (Canonical(CurrentDatabase, out var c) != Resolution.Valid)
                        return null; // ainda não validado: nenhum metadado (nunca o banco errado)
                    CurrentDatabase = c;
                    _currentUnvalidated = false;
                }
                return _service.GetDatabase(_conn, CurrentDatabase, _waitMs);
            }
            return Canonical(name, out var canonical) == Resolution.Valid
                ? _service.GetDatabase(_conn, canonical, Math.Min(_waitMs, 1500))
                : null;
        }

        public IReadOnlyList<string> GetDatabaseNames() => _service.GetDatabaseNames(_conn, Math.Min(_waitMs, 1000));

        public IReadOnlyList<ColumnInfo> GetColumns(DatabaseMetadata db, DbObject obj)
        {
            if (obj == null) return Array.Empty<ColumnInfo>();
            if (obj.Columns != null) return obj.Columns;
            return _waitMs > 0 && obj.IsSystem ? _service.EnsureSystemColumns(_conn, db, obj) : Array.Empty<ColumnInfo>();
        }
    }
}
