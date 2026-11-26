using System.Collections.Generic;

namespace SqlTextComplete.Core.Catalog
{
    public sealed class SqlSnippet
    {
        /// <param name="minVersion">Versão principal mínima do SQL Server (10 = 2008, 11 = 2012, 13 = 2016...).</param>
        /// <param name="maxVersion">Versão máxima (variantes para servidores antigos).</param>
        public SqlSnippet(string shortcut, string text, string description, int minVersion = 0, int maxVersion = int.MaxValue)
        {
            Shortcut = shortcut;
            Text = text;
            Description = description;
            MinVersion = minVersion;
            MaxVersion = maxVersion;
        }

        public int MinVersion { get; }
        public int MaxVersion { get; }

        /// <summary>Vale para a versão? (null = versão desconhecida: só as variantes atuais)</summary>
        public bool AppliesTo(int? version) =>
            version == null ? MaxVersion == int.MaxValue : version >= MinVersion && version <= MaxVersion;

        /// <summary>Atalho digitado (ex.: "ssf").</summary>
        public string Shortcut { get; }

        /// <summary>Texto expandido. "$|$" marca onde o cursor fica; quebras de linha usam \n.</summary>
        public string Text { get; }

        public string Description { get; }
    }

    public static class SnippetCatalog
    {
        public const string CaretMarker = "$|$";

        public static readonly IReadOnlyList<SqlSnippet> Defaults = new[]
        {
            new SqlSnippet("ssf", "SELECT * FROM $|$", "SELECT * FROM"),
            new SqlSnippet("sst", "SELECT TOP 100 * FROM $|$", "SELECT TOP 100 * FROM"),
            new SqlSnippet("scf", "SELECT COUNT(*) FROM $|$", "SELECT COUNT(*) FROM"),
            new SqlSnippet("sel", "SELECT $|$\nFROM ", "SELECT ... FROM"),
            new SqlSnippet("ii", "INSERT INTO $|$ ()\nVALUES ()", "INSERT INTO ... VALUES"),
            new SqlSnippet("iis", "INSERT INTO $|$ ()\nSELECT ", "INSERT INTO ... SELECT"),
            new SqlSnippet("upd", "UPDATE $|$\nSET \nWHERE ", "UPDATE ... SET ... WHERE"),
            new SqlSnippet("del", "DELETE FROM $|$\nWHERE ", "DELETE FROM ... WHERE"),
            new SqlSnippet("wh", "WHERE $|$", "WHERE"),
            new SqlSnippet("ob", "ORDER BY $|$", "ORDER BY"),
            new SqlSnippet("gb", "GROUP BY $|$", "GROUP BY"),
            new SqlSnippet("ij", "INNER JOIN $|$", "INNER JOIN"),
            new SqlSnippet("lj", "LEFT JOIN $|$", "LEFT JOIN"),
            new SqlSnippet("ca", "CROSS APPLY $|$", "CROSS APPLY"),
            new SqlSnippet("oa", "OUTER APPLY $|$", "OUTER APPLY"),
            new SqlSnippet("bt", "BEGIN TRANSACTION;\n$|$", "BEGIN TRANSACTION"),
            new SqlSnippet("ct", "COMMIT TRANSACTION;$|$", "COMMIT TRANSACTION"),
            new SqlSnippet("rt", "ROLLBACK TRANSACTION;$|$", "ROLLBACK TRANSACTION"),
            new SqlSnippet("be", "BEGIN\n    $|$\nEND", "BEGIN ... END"),
            new SqlSnippet("btc", "BEGIN TRY\n    $|$\nEND TRY\nBEGIN CATCH\n    THROW;\nEND CATCH", "BEGIN TRY ... END CATCH", minVersion: 11),
            new SqlSnippet("btc", "BEGIN TRY\n    $|$\nEND TRY\nBEGIN CATCH\n    DECLARE @msg nvarchar(2048);\n    SET @msg = ERROR_MESSAGE();\n    RAISERROR(@msg, 16, 1);\nEND CATCH", "BEGIN TRY ... END CATCH (SQL 2008)", maxVersion: 10),
            new SqlSnippet("tran", "BEGIN TRY\n    BEGIN TRANSACTION;\n\n    $|$\n\n    COMMIT TRANSACTION;\nEND TRY\nBEGIN CATCH\n    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;\n    THROW;\nEND CATCH", "Transação com TRY/CATCH", minVersion: 11),
            new SqlSnippet("tran", "BEGIN TRY\n    BEGIN TRANSACTION;\n\n    $|$\n\n    COMMIT TRANSACTION;\nEND TRY\nBEGIN CATCH\n    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;\n    DECLARE @msg nvarchar(2048);\n    SET @msg = ERROR_MESSAGE();\n    RAISERROR(@msg, 16, 1);\nEND CATCH", "Transação com TRY/CATCH (SQL 2008)", maxVersion: 10),
            new SqlSnippet("ife", "IF EXISTS (SELECT 1 FROM $|$ WHERE )\nBEGIN\n    \nEND", "IF EXISTS (...)"),
            new SqlSnippet("ifne", "IF NOT EXISTS (SELECT 1 FROM $|$ WHERE )\nBEGIN\n    \nEND", "IF NOT EXISTS (...)"),
            new SqlSnippet("cte", "WITH cte AS (\n    SELECT $|$\n)\nSELECT * FROM cte", "Common Table Expression"),
            new SqlSnippet("dec", "DECLARE @$|$ ", "DECLARE @variavel"),
            new SqlSnippet("cas", "CASE WHEN $|$ THEN  ELSE  END", "CASE WHEN ... END"),
            new SqlSnippet("rn", "ROW_NUMBER() OVER (PARTITION BY $|$ ORDER BY )", "ROW_NUMBER() OVER (...)"),
            new SqlSnippet("crp", "CREATE OR ALTER PROCEDURE dbo.$|$\nAS\nBEGIN\n    SET NOCOUNT ON;\n\nEND\nGO", "CREATE OR ALTER PROCEDURE", minVersion: 13),
            new SqlSnippet("crp", "CREATE PROCEDURE dbo.$|$\nAS\nBEGIN\n    SET NOCOUNT ON;\n\nEND\nGO", "CREATE PROCEDURE", maxVersion: 12),
            new SqlSnippet("crv", "CREATE OR ALTER VIEW dbo.$|$\nAS\nSELECT \nFROM \nGO", "CREATE OR ALTER VIEW", minVersion: 13),
            new SqlSnippet("crv", "CREATE VIEW dbo.$|$\nAS\nSELECT \nFROM \nGO", "CREATE VIEW", maxVersion: 12),
            new SqlSnippet("crf", "CREATE OR ALTER FUNCTION dbo.$|$ ()\nRETURNS TABLE\nAS\nRETURN\n(\n    SELECT \n)\nGO", "CREATE OR ALTER FUNCTION (inline)", minVersion: 13),
            new SqlSnippet("crf", "CREATE FUNCTION dbo.$|$ ()\nRETURNS TABLE\nAS\nRETURN\n(\n    SELECT \n)\nGO", "CREATE FUNCTION (inline)", maxVersion: 12),
            new SqlSnippet("crt", "CREATE TABLE dbo.$|$\n(\n    Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ PRIMARY KEY,\n    \n);", "CREATE TABLE"),
            new SqlSnippet("dti", "DROP TABLE IF EXISTS $|$;", "DROP TABLE IF EXISTS", minVersion: 13),
            new SqlSnippet("dti", "IF OBJECT_ID(N'$|$', N'U') IS NOT NULL\n    DROP TABLE ;", "DROP TABLE se existir (SQL 2008)", maxVersion: 12),
            new SqlSnippet("tt", "CREATE TABLE #$|$\n(\n    \n);", "Tabela temporária"),
            new SqlSnippet("cur", "DECLARE cur CURSOR LOCAL FAST_FORWARD FOR\n    SELECT $|$\nOPEN cur;\nFETCH NEXT FROM cur INTO ;\nWHILE @@FETCH_STATUS = 0\nBEGIN\n    \n    FETCH NEXT FROM cur INTO ;\nEND\nCLOSE cur;\nDEALLOCATE cur;", "Cursor completo"),
            new SqlSnippet("sp", "EXEC sp_help '$|$';", "sp_help"),
            new SqlSnippet("who", "EXEC sp_who2;$|$", "sp_who2"),
            new SqlSnippet("snc", "SET NOCOUNT ON;\n$|$", "SET NOCOUNT ON"),
        };
    }
}
