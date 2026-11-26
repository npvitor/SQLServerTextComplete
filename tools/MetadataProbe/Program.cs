using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Formatting;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Ssms.Connection;

namespace SqlTextComplete.MetadataProbe
{
    /// <summary>
    /// Uso:  MetadataProbe.exe servidor [banco1 banco2 ...]
    /// Autenticação: Windows por padrão; para login SQL defina SQLTC_USER e SQLTC_PASSWORD (variáveis de ambiente).
    /// Tudo é somente leitura (catálogo sys.* e definições de módulos).
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("Uso: MetadataProbe <servidor> [bancos...]   (login SQL via SQLTC_USER / SQLTC_PASSWORD)");
                return 2;
            }

            string server = args[0];
            string user = Environment.GetEnvironmentVariable("SQLTC_USER");
            string password = Environment.GetEnvironmentVariable("SQLTC_PASSWORD");

            var conn = new ConnectionDescriptor("probe", server, "master", db =>
            {
                var b = new SqlConnectionStringBuilder
                {
                    DataSource = server,
                    InitialCatalog = string.IsNullOrEmpty(db) ? "master" : db,
                    ApplicationName = "SqlTextComplete.MetadataProbe",
                    ConnectTimeout = 10,
                };
                if (string.IsNullOrEmpty(user)) b.IntegratedSecurity = true;
                else { b.UserID = user; b.Password = password ?? ""; }
                return new SqlConnection(b.ConnectionString);
            });

            List<string> dbs;
            try
            {
                dbs = args.Length > 1 ? args.Skip(1).ToList() : MetadataLoader.LoadDatabaseNames(conn);
            }
            catch (Exception ex)
            {
                Console.WriteLine("FALHA ao listar bancos: " + ex.Message);
                return 1;
            }
            Console.WriteLine($"Bancos acessíveis: {dbs.Count}");

            int failures = 0;
            var totals = new Totals();
            foreach (var db in dbs)
            {
                try { ProbeDatabase(conn, db, totals); }
                catch (Exception ex)
                {
                    failures++;
                    Console.WriteLine($"[{db}] FALHA: {ex.GetType().Name}: {ex.Message}");
                }
            }

            Console.WriteLine();
            Console.WriteLine($"RESUMO: bancos={dbs.Count} falhas={failures} | módulos formatados={totals.Formatted} " +
                              $"equivalentes={totals.Equivalent} divergentes={totals.Divergent} | " +
                              $"completações={totals.Completions} tempo médio motor={(totals.Completions == 0 ? 0 : totals.EngineMs / totals.Completions):F1} ms " +
                              $"máx={totals.EngineMaxMs:F0} ms | erros do motor={totals.EngineErrors}");
            foreach (var d in totals.DivergentNames.Take(20))
                Console.WriteLine("  divergente: " + d);
            return failures == 0 && totals.Divergent == 0 && totals.EngineErrors == 0 ? 0 : 1;
        }

        private sealed class Totals
        {
            public int Formatted, Equivalent, Divergent, Completions, EngineErrors;
            public double EngineMs, EngineMaxMs;
            public List<string> DivergentNames = new List<string>();
        }

        private sealed class SingleDbProvider : IMetadataProvider
        {
            private readonly DatabaseMetadata _db;
            private readonly ConnectionDescriptor _conn;
            public SingleDbProvider(DatabaseMetadata db, ConnectionDescriptor conn) { _db = db; _conn = conn; }
            public string CurrentDatabase => _db.DatabaseName;
            public DatabaseMetadata GetDatabase(string name) =>
                name == null || string.Equals(name, _db.DatabaseName, StringComparison.OrdinalIgnoreCase) ? _db : null;
            public IReadOnlyList<string> GetDatabaseNames() => new[] { _db.DatabaseName };
            public IReadOnlyList<ColumnInfo> GetColumns(DatabaseMetadata db, DbObject obj)
            {
                if (obj.Columns != null) return obj.Columns;
                if (!obj.IsSystem || !obj.HasColumns) return Array.Empty<ColumnInfo>();
                obj.Columns = MetadataLoader.LoadSystemColumns(_conn, db.DatabaseName, obj.ObjectId);
                return obj.Columns;
            }
        }

        private static void ProbeDatabase(ConnectionDescriptor conn, string dbName, Totals totals)
        {
            var sw = Stopwatch.StartNew();
            var db = MetadataLoader.Load(conn, dbName);
            sw.Stop();

            var user = db.Objects.Where(o => !o.IsSystem).ToList();
            int cols = user.Where(o => o.Columns != null).Sum(o => o.Columns.Count);
            int pks = user.Where(o => o.Columns != null).Sum(o => o.Columns.Count(c => c.IsPrimaryKey));
            int pars = user.Sum(o => o.Parameters.Count);
            Console.WriteLine(
                $"[{dbName}] v{db.ServerMajorVersion} compat {db.CompatibilityLevel} (efetiva {db.EffectiveVersion}) | {sw.ElapsedMilliseconds} ms | " +
                $"schemas={db.Schemas.Count} tabelas={user.Count(o => o.Type == DbObjectType.Table)} views={user.Count(o => o.Type == DbObjectType.View)} " +
                $"procs={user.Count(o => o.Type == DbObjectType.Procedure)} funções={user.Count(o => o.Type == DbObjectType.ScalarFunction || o.Type == DbObjectType.TableFunction)} " +
                $"colunas={cols} pk={pks} parâmetros={pars} fks={db.ForeignKeys.Count} sinônimos={user.Count(o => o.Type == DbObjectType.Synonym)} " +
                $"tipos={db.UserTypes.Count} sistema={db.Objects.Count - user.Count}");

            var md = new SingleDbProvider(db, conn);
            var engine = new CompletionEngine();

            // 1) colunas via alias, para várias tabelas
            foreach (var t in user.Where(o => o.Type == DbObjectType.Table).Take(30))
                Run(totals, engine, md, $"SELECT x.| FROM {Q(t)} x", r => r.Items.Count(i => i.Kind == SqlCompletionKind.Column && i.FilterText != "*") == t.Columns.Count);

            // 2) JOIN pela FK
            foreach (var fk in db.ForeignKeys.Take(20))
            {
                var child = db.GetById(fk.ParentObjectId);
                var parent = db.GetById(fk.ReferencedObjectId);
                if (child == null || parent == null || child == parent) continue;
                Run(totals, engine, md, $"SELECT * FROM {Q(parent)} p JOIN {Q(child)} c ON |",
                    r => r.Items.Any(i => i.Kind == SqlCompletionKind.JoinCondition));
            }

            // 3) parâmetros de procedures
            foreach (var p in user.Where(o => o.Type == DbObjectType.Procedure && o.Parameters.Count > 0).Take(20))
                Run(totals, engine, md, $"EXEC {Q(p)} |", r => r.Items.Count(i => i.Kind == SqlCompletionKind.Parameter) == p.Parameters.Count);

            // 4) objetos de sistema (colunas carregadas sob demanda)
            Run(totals, engine, md, "SELECT o.| FROM sys.objects o", r => r.Items.Any(i => i.DisplayText == "object_id"));

            // 5) versão: no 2008 não pode sugerir funções/snippets de versões novas
            if (db.EffectiveVersion is int v && v <= 10)
            {
                // IIF não existe no 2008: só pode aparecer como equivalente (CASE WHEN), nunca a função crua
                Run(totals, engine, md, "SELECT II|", r =>
                    r.Items.Where(i => i.DisplayText == "IIF").All(i => i.Kind == SqlCompletionKind.Snippet && i.InsertText.StartsWith("CASE WHEN")) &&
                    r.Items.Any(i => i.DisplayText == "IIF"));
                Run(totals, engine, md, "tran|", r => r.Items.Where(i => i.Kind == SqlCompletionKind.Snippet).All(i => !i.InsertText.Contains("THROW")));
                Run(totals, engine, md, "crp|", r => r.Items.Where(i => i.Kind == SqlCompletionKind.Snippet).All(i => !i.InsertText.Contains("OR ALTER")));
            }

            // 5b) versões novas: o que existe deve aparecer, o que não existe não
            if (db.EffectiveVersion is int ev && ev >= 13)
            {
                Run(totals, engine, md, "SELECT STRING_S|", r => r.Items.Any(i => i.DisplayText == "STRING_SPLIT"));
                Run(totals, engine, md, "crp|", r => r.Items.Where(i => i.Kind == SqlCompletionKind.Snippet).Any(i => i.InsertText.Contains("OR ALTER")));
                Run(totals, engine, md, "SELECT REGEXP|", r => ev >= 17
                    ? r.Items.Any(i => i.DisplayText == "REGEXP_LIKE")
                    : r.Items.All(i => i.DisplayText != "REGEXP_LIKE"));
            }

            // 6) formatador em todo o código do banco: precisa preservar todos os tokens
            using (var cn = conn.Create(dbName))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = "SET NOCOUNT ON; SELECT TOP (2000) SCHEMA_NAME(o.schema_id) + '.' + o.name, m.definition " +
                                      "FROM sys.sql_modules m JOIN sys.objects o ON o.object_id = m.object_id " +
                                      "WHERE o.is_ms_shipped = 0 AND m.definition IS NOT NULL";
                    cmd.CommandTimeout = 60;
                    var formatter = new SqlFormatter();
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            string name = r.GetString(0), def = r.GetString(1);
                            totals.Formatted++;
                            string formatted;
                            try { formatted = formatter.Format(def); }
                            catch (Exception ex)
                            {
                                totals.Divergent++;
                                totals.DivergentNames.Add($"{dbName}.{name} (exceção {ex.GetType().Name})");
                                continue;
                            }
                            if (SqlFormatter.IsEquivalent(def, formatted)) totals.Equivalent++;
                            else
                            {
                                totals.Divergent++;
                                totals.DivergentNames.Add($"{dbName}.{name}: {FirstDifference(def, formatted)}");
                            }

                            // motor no fim do módulo (texto grande e real)
                            Run(totals, engine, md, def + "\nSELECT |", null);
                        }
                    }
                }
            }
        }

        /// <summary>Primeiro token diferente (sem mostrar o código inteiro).</summary>
        private static string FirstDifference(string original, string formatted)
        {
            var a = SqlTextComplete.Core.Parsing.SqlTokenizer.Tokenize(original);
            var b = SqlTextComplete.Core.Parsing.SqlTokenizer.Tokenize(formatted);
            int n = Math.Min(a.Count, b.Count);
            for (int i = 0; i < n; i++)
            {
                if (a[i].Kind != b[i].Kind || !string.Equals(a[i].Text.TrimEnd(), b[i].Text.TrimEnd(), StringComparison.OrdinalIgnoreCase))
                    return $"token {i}: {a[i].Kind} «{Short(a[i].Text)}» -> {b[i].Kind} «{Short(b[i].Text)}» (antes: «{Short(original.Substring(Math.Max(0, a[i].Start - 40), Math.Min(40, a[i].Start)))}»)";
            }
            return $"quantidade de tokens {a.Count} -> {b.Count}";
        }

        private static string Q(DbObject o) => IdentifierHelper.Quote(o.Schema) + "." + IdentifierHelper.Quote(o.Name);

        private static void Run(Totals totals, CompletionEngine engine, IMetadataProvider md, string textWithCaret, Func<CompletionResult, bool> check)
        {
            int caret = textWithCaret.LastIndexOf('|');
            string text = textWithCaret.Remove(caret, 1);
            var sw = Stopwatch.StartNew();
            try
            {
                var r = engine.GetCompletions(text, caret, md);
                sw.Stop();
                totals.Completions++;
                totals.EngineMs += sw.Elapsed.TotalMilliseconds;
                totals.EngineMaxMs = Math.Max(totals.EngineMaxMs, sw.Elapsed.TotalMilliseconds);
                if (check != null && !check(r))
                {
                    totals.EngineErrors++;
                    Console.WriteLine($"  verificação falhou: {Short(textWithCaret)} | {r.DebugInfo}");
                }
            }
            catch (Exception ex)
            {
                totals.EngineErrors++;
                Console.WriteLine($"  EXCEÇÃO no motor: {Short(textWithCaret)} | {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static string Short(string s)
        {
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= 90 ? s : "..." + s.Substring(s.Length - 90);
        }
    }
}
