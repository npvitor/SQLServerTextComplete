using System;
using System.Collections.Generic;
using System.Linq;

namespace SqlTextComplete.Core.Metadata
{
    public enum DbObjectType
    {
        Table,
        View,
        Procedure,
        ScalarFunction,
        TableFunction,
        Synonym,
        AggregateFunction,
    }

    public sealed class ColumnInfo
    {
        public ColumnInfo(string name, string dataType, bool isNullable, int ordinal,
            bool isIdentity = false, bool isPrimaryKey = false, bool isComputed = false)
        {
            Name = name;
            DataType = dataType;
            IsNullable = isNullable;
            Ordinal = ordinal;
            IsIdentity = isIdentity;
            IsPrimaryKey = isPrimaryKey;
            IsComputed = isComputed;
        }

        public string Name { get; }
        public string DataType { get; }
        public bool IsNullable { get; }
        public int Ordinal { get; }
        public bool IsIdentity { get; }
        public bool IsPrimaryKey { get; set; }
        public bool IsComputed { get; }

        public string Describe()
        {
            var s = DataType ?? "";
            if (IsPrimaryKey) s += ", PK";
            if (IsIdentity) s += ", identity";
            if (IsComputed) s += ", computed";
            s += IsNullable ? ", null" : ", not null";
            return s;
        }
    }

    public sealed class ParameterInfo
    {
        public ParameterInfo(string name, string dataType, bool isOutput, bool hasDefault, int ordinal)
        {
            Name = name;
            DataType = dataType;
            IsOutput = isOutput;
            HasDefault = hasDefault;
            Ordinal = ordinal;
        }

        public string Name { get; }
        public string DataType { get; }
        public bool IsOutput { get; }
        public bool HasDefault { get; }
        public int Ordinal { get; }

        public override string ToString() =>
            Name + " " + DataType + (IsOutput ? " OUTPUT" : "") + (HasDefault ? " = default" : "");
    }

    public sealed class DbObject
    {
        private IReadOnlyList<ColumnInfo> _columns;

        public DbObject(int objectId, string schema, string name, DbObjectType type, bool isSystem = false)
        {
            ObjectId = objectId;
            Schema = schema;
            Name = name;
            Type = type;
            IsSystem = isSystem;
        }

        public int ObjectId { get; }
        public string Schema { get; }
        public string Name { get; }
        public DbObjectType Type { get; }
        public bool IsSystem { get; }

        /// <summary>Null = colunas ainda não carregadas (objetos de sistema são carregados sob demanda).</summary>
        public IReadOnlyList<ColumnInfo> Columns
        {
            get => _columns;
            set => _columns = value;
        }

        public List<ParameterInfo> Parameters { get; } = new List<ParameterInfo>();

        /// <summary>Para sinônimos: nome do objeto base.</summary>
        public string BaseObjectName { get; set; }

        public bool HasColumns => Type == DbObjectType.Table || Type == DbObjectType.View || Type == DbObjectType.TableFunction;

        public string FullName => Schema + "." + Name;

        public string TypeDescription
        {
            get
            {
                switch (Type)
                {
                    case DbObjectType.Table: return "tabela";
                    case DbObjectType.View: return "view";
                    case DbObjectType.Procedure: return "procedure";
                    case DbObjectType.ScalarFunction: return "função escalar";
                    case DbObjectType.TableFunction: return "função de tabela";
                    case DbObjectType.Synonym: return "sinônimo";
                    case DbObjectType.AggregateFunction: return "função de agregação";
                    default: return Type.ToString();
                }
            }
        }

        public ColumnInfo FindColumn(string name) =>
            _columns?.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        public override string ToString() => FullName;
    }

    public sealed class ForeignKeyInfo
    {
        public ForeignKeyInfo(string name, int parentObjectId, int referencedObjectId)
        {
            Name = name;
            ParentObjectId = parentObjectId;
            ReferencedObjectId = referencedObjectId;
        }

        public string Name { get; }
        public int ParentObjectId { get; }
        public int ReferencedObjectId { get; }

        /// <summary>Pares (coluna na tabela filha, coluna na tabela referenciada).</summary>
        public List<KeyValuePair<string, string>> ColumnPairs { get; } = new List<KeyValuePair<string, string>>();
    }

    public sealed class UserTypeInfo
    {
        public UserTypeInfo(string schema, string name, bool isTableType)
        {
            Schema = schema;
            Name = name;
            IsTableType = isTableType;
        }

        public string Schema { get; }
        public string Name { get; }
        public bool IsTableType { get; }
    }

    /// <summary>Snapshot imutável (após carga) dos metadados de um banco.</summary>
    public sealed class DatabaseMetadata
    {
        private readonly Dictionary<int, DbObject> _byId = new Dictionary<int, DbObject>();
        private readonly Dictionary<string, List<DbObject>> _byName = new Dictionary<string, List<DbObject>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<DbObject> _objects = new List<DbObject>();

        public DatabaseMetadata(string databaseName, string defaultSchema = "dbo")
        {
            DatabaseName = databaseName;
            DefaultSchema = string.IsNullOrEmpty(defaultSchema) ? "dbo" : defaultSchema;
        }

        public string DatabaseName { get; }
        public string DefaultSchema { get; }
        public List<string> Schemas { get; } = new List<string>();
        public IReadOnlyList<DbObject> Objects => _objects;
        public List<ForeignKeyInfo> ForeignKeys { get; } = new List<ForeignKeyInfo>();
        public List<UserTypeInfo> UserTypes { get; } = new List<UserTypeInfo>();
        public DateTime LoadedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Versão principal do servidor (10 = 2008/2008 R2, 11 = 2012 ... 17 = 2025); null = desconhecida.</summary>
        public int? ServerMajorVersion { get; set; }

        /// <summary>Nível de compatibilidade do banco (100, 110 ... 170); null = desconhecido.</summary>
        public int? CompatibilityLevel { get; set; }

        /// <summary>
        /// Versão de T-SQL efetivamente disponível: o menor entre o servidor e o nível de compatibilidade do banco
        /// (ex.: banco com compatibilidade 100 num SQL 2019 não aceita STRING_SPLIT).
        /// </summary>
        public int? EffectiveVersion
        {
            get
            {
                int? compat = CompatibilityLevel / 10;
                if (ServerMajorVersion == null) return compat;
                if (compat == null) return ServerMajorVersion;
                return Math.Min(ServerMajorVersion.Value, compat.Value);
            }
        }

        public void AddObject(DbObject obj)
        {
            _objects.Add(obj);
            _byId[obj.ObjectId] = obj;
            if (!_byName.TryGetValue(obj.Name, out var list))
                _byName[obj.Name] = list = new List<DbObject>();
            list.Add(obj);
        }

        public DbObject GetById(int id) => _byId.TryGetValue(id, out var o) ? o : null;

        public bool HasSchema(string schema) =>
            Schemas.Any(s => string.Equals(s, schema, StringComparison.OrdinalIgnoreCase));

        public IEnumerable<DbObject> ObjectsInSchema(string schema) =>
            _objects.Where(o => string.Equals(o.Schema, schema, StringComparison.OrdinalIgnoreCase));

        /// <summary>Encontra um objeto. Sem schema: schema padrão, depois dbo, depois qualquer schema (se único).</summary>
        public DbObject FindObject(string schema, string name)
        {
            if (string.IsNullOrEmpty(name) || !_byName.TryGetValue(name, out var list) || list.Count == 0)
                return null;

            if (!string.IsNullOrEmpty(schema))
                return list.FirstOrDefault(o => string.Equals(o.Schema, schema, StringComparison.OrdinalIgnoreCase));

            return list.FirstOrDefault(o => string.Equals(o.Schema, DefaultSchema, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(o => string.Equals(o.Schema, "dbo", StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(o => !o.IsSystem)
                ?? list[0];
        }

        /// <summary>Quantos objetos (não-sistema) têm este nome em schemas diferentes.</summary>
        public int CountByName(string name) =>
            _byName.TryGetValue(name, out var list) ? list.Count(o => !o.IsSystem) : 0;

        public IEnumerable<ForeignKeyInfo> ForeignKeysBetween(int objectA, int objectB) =>
            ForeignKeys.Where(fk =>
                (fk.ParentObjectId == objectA && fk.ReferencedObjectId == objectB) ||
                (fk.ParentObjectId == objectB && fk.ReferencedObjectId == objectA));
    }

    /// <summary>Fonte de metadados usada pelo motor. A implementação pode bloquear (com timeout) enquanto carrega.</summary>
    public interface IMetadataProvider
    {
        /// <summary>Banco atual da janela de consulta (já considerando USE no script).</summary>
        string CurrentDatabase { get; }

        /// <summary>Metadados de um banco (null = atual). Pode retornar null se indisponível.</summary>
        DatabaseMetadata GetDatabase(string name);

        IReadOnlyList<string> GetDatabaseNames();

        /// <summary>Garante as colunas do objeto (carregamento sob demanda). Nunca retorna null.</summary>
        IReadOnlyList<ColumnInfo> GetColumns(DatabaseMetadata db, DbObject obj);
    }

    /// <summary>Provedor vazio (sem conexão): só palavras-chave.</summary>
    public sealed class EmptyMetadataProvider : IMetadataProvider
    {
        public static readonly EmptyMetadataProvider Instance = new EmptyMetadataProvider();
        public string CurrentDatabase => null;
        public DatabaseMetadata GetDatabase(string name) => null;
        public IReadOnlyList<string> GetDatabaseNames() => Array.Empty<string>();
        public IReadOnlyList<ColumnInfo> GetColumns(DatabaseMetadata db, DbObject obj) =>
            obj?.Columns ?? (IReadOnlyList<ColumnInfo>)Array.Empty<ColumnInfo>();
    }

    /// <summary>Provedor em memória (testes e cenários offline).</summary>
    public sealed class InMemoryMetadataProvider : IMetadataProvider
    {
        private readonly Dictionary<string, DatabaseMetadata> _dbs = new Dictionary<string, DatabaseMetadata>(StringComparer.OrdinalIgnoreCase);

        public InMemoryMetadataProvider(params DatabaseMetadata[] databases)
        {
            foreach (var d in databases) _dbs[d.DatabaseName] = d;
            CurrentDatabase = databases.Length > 0 ? databases[0].DatabaseName : null;
        }

        public string CurrentDatabase { get; set; }

        public DatabaseMetadata GetDatabase(string name)
        {
            name = name ?? CurrentDatabase;
            return name != null && _dbs.TryGetValue(name, out var d) ? d : null;
        }

        public IReadOnlyList<string> GetDatabaseNames() => _dbs.Keys.ToList();

        public IReadOnlyList<ColumnInfo> GetColumns(DatabaseMetadata db, DbObject obj) =>
            obj?.Columns ?? (IReadOnlyList<ColumnInfo>)Array.Empty<ColumnInfo>();
    }
}
