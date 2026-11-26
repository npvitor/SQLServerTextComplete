using System;
using System.Collections.Generic;
using System.Data;
using SqlTextComplete.Core.Metadata;

namespace SqlTextComplete.Ssms.Connection
{
    /// <summary>
    /// Lê o catálogo (sys.*) com consultas fixas e somente leitura. Nada do texto do usuário é enviado ao servidor;
    /// o único valor variável (object_id) vai como parâmetro.
    /// </summary>
    internal static class MetadataLoader
    {
        private const int CommandTimeoutSeconds = 30;
        private const int MaxColumns = 400000;

        private const string Prelude =
            "SET NOCOUNT ON; SET LOCK_TIMEOUT 3000; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;\n";

        private const string LoadSql = Prelude + @"
SELECT DB_NAME(), SCHEMA_NAME(), CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)),
       (SELECT compatibility_level FROM sys.databases WHERE database_id = DB_ID()),
       CAST(SERVERPROPERTY('EngineEdition') AS int);
SELECT name FROM sys.schemas WHERE schema_id < 16384 ORDER BY name;
SELECT o.object_id, s.name, o.name, o.type, o.is_ms_shipped
FROM sys.all_objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
WHERE o.type IN ('U','V','P','PC','X','FN','FS','IF','TF','FT','AF','SN')
  AND (o.is_ms_shipped = 0 OR s.name IN ('sys','INFORMATION_SCHEMA'));
SELECT c.object_id, c.name, TYPE_NAME(c.user_type_id), c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity, c.is_computed, c.column_id
FROM sys.columns c JOIN sys.objects o ON o.object_id = c.object_id
WHERE o.is_ms_shipped = 0 AND o.type IN ('U','V','IF','TF','FT')
ORDER BY c.object_id, c.column_id;
SELECT ic.object_id, ic.column_id
FROM sys.index_columns ic
JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
JOIN sys.objects o ON o.object_id = i.object_id
WHERE i.is_primary_key = 1 AND o.is_ms_shipped = 0;
SELECT p.object_id, p.name, TYPE_NAME(p.user_type_id), p.max_length, p.precision, p.scale, p.is_output, p.has_default_value, p.parameter_id
FROM sys.parameters p JOIN sys.objects o ON o.object_id = p.object_id
WHERE o.is_ms_shipped = 0 AND p.parameter_id > 0
ORDER BY p.object_id, p.parameter_id;
SELECT fk.name, fkc.parent_object_id, pc.name, fkc.referenced_object_id, rc.name, fkc.constraint_object_id
FROM sys.foreign_key_columns fkc
JOIN sys.foreign_keys fk ON fk.object_id = fkc.constraint_object_id
JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
ORDER BY fkc.constraint_object_id, fkc.constraint_column_id;
SELECT object_id, base_object_name FROM sys.synonyms;
SELECT SCHEMA_NAME(t.schema_id), t.name, t.is_table_type FROM sys.types t WHERE t.is_user_defined = 1;";

        private const string DatabasesSql = Prelude +
            "SELECT name FROM sys.databases WHERE state = 0 AND HAS_DBACCESS(name) = 1 ORDER BY name;";

        private const string SystemColumnsSql = Prelude +
            "SELECT name, TYPE_NAME(user_type_id), max_length, precision, scale, is_nullable, column_id " +
            "FROM sys.all_columns WHERE object_id = @id ORDER BY column_id;";

        public static DatabaseMetadata Load(ConnectionDescriptor conn, string database)
        {
            using (var cn = conn.Create(database))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = LoadSql;
                    cmd.CommandTimeout = CommandTimeoutSeconds;
                    using (var r = cmd.ExecuteReader())
                        return Read(r);
                }
            }
        }

        public static List<string> LoadDatabaseNames(ConnectionDescriptor conn)
        {
            var list = new List<string>();
            using (var cn = conn.Create(conn.Database))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = DatabasesSql;
                    cmd.CommandTimeout = CommandTimeoutSeconds;
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) list.Add(r.GetString(0));
                }
            }
            return list;
        }

        public static List<ColumnInfo> LoadSystemColumns(ConnectionDescriptor conn, string database, int objectId)
        {
            var list = new List<ColumnInfo>();
            using (var cn = conn.Create(database))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = SystemColumnsSql;
                    cmd.CommandTimeout = 10;
                    var p = cmd.CreateParameter();
                    p.ParameterName = "@id";
                    p.DbType = DbType.Int32;
                    p.Value = objectId;
                    cmd.Parameters.Add(p);
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                            list.Add(new ColumnInfo(r.GetString(0),
                                FormatType(Str(r, 1), Short(r, 2), Byte(r, 3), Byte(r, 4)),
                                r.GetBoolean(5), r.GetInt32(6)));
                }
            }
            return list;
        }

        private static DatabaseMetadata Read(IDataReader r)
        {
            // 1) banco e schema padrão
            string dbName = null, defaultSchema = null, productVersion = null;
            int? compat = null, engineEdition = null;
            if (r.Read())
            {
                dbName = Str(r, 0);
                defaultSchema = Str(r, 1);
                productVersion = Str(r, 2);
                if (!r.IsDBNull(3)) compat = Convert.ToInt32(r.GetValue(3));
                if (!r.IsDBNull(4)) engineEdition = Convert.ToInt32(r.GetValue(4));
            }
            var md = new DatabaseMetadata(dbName, defaultSchema)
            {
                // Azure SQL (Database, Managed Instance, Synapse, Edge) sempre informa ProductVersion 12.x, mesmo com
                // recursos novos: lá vale só o nível de compatibilidade do banco
                ServerMajorVersion = IsAzure(engineEdition) ? null : ParseMajor(productVersion),
                CompatibilityLevel = compat,
            };

            // 2) schemas
            r.NextResult();
            while (r.Read()) md.Schemas.Add(r.GetString(0));

            // 3) objetos
            r.NextResult();
            while (r.Read())
            {
                var type = MapType(Str(r, 3)?.Trim());
                if (type == null) continue;
                bool isSystem = r.GetBoolean(4);
                var obj = new DbObject(r.GetInt32(0), r.GetString(1), r.GetString(2), type.Value, isSystem);
                if (!isSystem && obj.HasColumns) obj.Columns = new List<ColumnInfo>();
                md.AddObject(obj);
            }

            // 4) colunas
            r.NextResult();
            int count = 0;
            DbObject current = null;
            List<ColumnInfo> currentCols = null;
            while (r.Read())
            {
                if (++count > MaxColumns) continue; // proteção de memória em bancos enormes
                int id = r.GetInt32(0);
                if (current == null || current.ObjectId != id)
                {
                    current = md.GetById(id);
                    currentCols = current?.Columns as List<ColumnInfo>;
                }
                if (currentCols == null) continue;
                currentCols.Add(new ColumnInfo(r.GetString(1),
                    FormatType(Str(r, 2), Short(r, 3), Byte(r, 4), Byte(r, 5)),
                    r.GetBoolean(6), r.GetInt32(9), r.GetBoolean(7), false, r.GetBoolean(8)));
            }

            // 5) chaves primárias
            r.NextResult();
            while (r.Read())
            {
                var obj = md.GetById(r.GetInt32(0));
                var cols = obj?.Columns;
                if (cols == null) continue;
                int colId = r.GetInt32(1);
                foreach (var c in cols)
                    if (c.Ordinal == colId) c.IsPrimaryKey = true;
            }

            // 6) parâmetros
            r.NextResult();
            while (r.Read())
            {
                var obj = md.GetById(r.GetInt32(0));
                if (obj == null) continue;
                obj.Parameters.Add(new ParameterInfo(Str(r, 1),
                    FormatType(Str(r, 2), Short(r, 3), Byte(r, 4), Byte(r, 5)),
                    r.GetBoolean(6), r.GetBoolean(7), r.GetInt32(8)));
            }

            // 7) chaves estrangeiras
            r.NextResult();
            ForeignKeyInfo fk = null;
            int fkId = -1;
            while (r.Read())
            {
                int id = r.GetInt32(5);
                if (fk == null || id != fkId)
                {
                    fk = new ForeignKeyInfo(r.GetString(0), r.GetInt32(1), r.GetInt32(3));
                    fkId = id;
                    md.ForeignKeys.Add(fk);
                }
                fk.ColumnPairs.Add(new KeyValuePair<string, string>(r.GetString(2), r.GetString(4)));
            }

            // 8) sinônimos
            r.NextResult();
            while (r.Read())
            {
                var obj = md.GetById(r.GetInt32(0));
                if (obj != null) obj.BaseObjectName = Str(r, 1);
            }

            // 9) tipos do usuário
            r.NextResult();
            while (r.Read())
                md.UserTypes.Add(new UserTypeInfo(Str(r, 0), Str(r, 1), r.GetBoolean(2)));

            md.LoadedAtUtc = DateTime.UtcNow;
            return md;
        }

        /// <summary>SERVERPROPERTY('EngineEdition'): 5 = Azure SQL Database, 6 = Synapse, 8 = Managed Instance, 9 = Edge, 11 = Synapse serverless.</summary>
        internal static bool IsAzure(int? engineEdition) =>
            engineEdition == 5 || engineEdition == 6 || engineEdition == 8 || engineEdition == 9 || engineEdition == 11;

        /// <summary>"10.50.6220.0" -> 10</summary>
        internal static int? ParseMajor(string productVersion)
        {
            if (string.IsNullOrEmpty(productVersion)) return null;
            int dot = productVersion.IndexOf('.');
            return int.TryParse(dot > 0 ? productVersion.Substring(0, dot) : productVersion, out var v) ? v : (int?)null;
        }

        private static DbObjectType? MapType(string t)
        {
            switch (t)
            {
                case "U": return DbObjectType.Table;
                case "V": return DbObjectType.View;
                case "P":
                case "PC":
                case "X": return DbObjectType.Procedure;
                case "FN":
                case "FS": return DbObjectType.ScalarFunction;
                case "IF":
                case "TF":
                case "FT": return DbObjectType.TableFunction;
                case "AF": return DbObjectType.AggregateFunction;
                case "SN": return DbObjectType.Synonym;
                default: return null;
            }
        }

        private static string Str(IDataRecord r, int i) => r.IsDBNull(i) ? null : r.GetValue(i).ToString();
        private static short Short(IDataRecord r, int i) => r.IsDBNull(i) ? (short)0 : Convert.ToInt16(r.GetValue(i));
        private static byte Byte(IDataRecord r, int i) => r.IsDBNull(i) ? (byte)0 : Convert.ToByte(r.GetValue(i));

        internal static string FormatType(string name, short maxLength, byte precision, byte scale)
        {
            if (string.IsNullOrEmpty(name)) return name;
            switch (name.ToLowerInvariant())
            {
                case "varchar":
                case "char":
                case "varbinary":
                case "binary":
                    return name + "(" + (maxLength == -1 ? "max" : maxLength.ToString()) + ")";
                case "nvarchar":
                case "nchar":
                    return name + "(" + (maxLength == -1 ? "max" : (maxLength / 2).ToString()) + ")";
                case "decimal":
                case "numeric":
                    return name + "(" + precision + "," + scale + ")";
                case "datetime2":
                case "time":
                case "datetimeoffset":
                    return name + "(" + scale + ")";
                default:
                    return name;
            }
        }
    }
}
