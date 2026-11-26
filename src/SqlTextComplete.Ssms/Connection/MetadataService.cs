using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

    /// <summary>Visão do cache para um pedido de completação (banco atual + tempos máximos de espera).</summary>
    internal sealed class RequestMetadataProvider : IMetadataProvider
    {
        private readonly MetadataService _service;
        private readonly ConnectionDescriptor _conn;
        private readonly int _waitMs;

        public RequestMetadataProvider(MetadataService service, ConnectionDescriptor conn, string currentDatabase, int waitMs)
        {
            _service = service;
            _conn = conn;
            CurrentDatabase = currentDatabase;
            _waitMs = waitMs;
        }

        public string CurrentDatabase { get; }

        public DatabaseMetadata GetDatabase(string name)
        {
            bool current = name == null || string.Equals(name, CurrentDatabase, StringComparison.OrdinalIgnoreCase);
            return _service.GetDatabase(_conn, current ? CurrentDatabase : name, current ? _waitMs : Math.Min(_waitMs, 1500));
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
