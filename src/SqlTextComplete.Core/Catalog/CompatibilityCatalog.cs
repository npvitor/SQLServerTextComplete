using System;
using System.Collections.Generic;

namespace SqlTextComplete.Core.Catalog
{
    /// <summary>Equivalente, para servidores antigos, de uma função/comando que só existe em versões novas.</summary>
    public sealed class CompatEquivalent
    {
        public CompatEquivalent(string name, string text, string note)
        {
            Name = name;
            Text = text;
            Note = note;
        }

        /// <summary>Nome moderno que o usuário digita (IIF, CONCAT...).</summary>
        public string Name { get; }

        /// <summary>Texto inserido (com <see cref="SnippetCatalog.CaretMarker"/>), válido desde o SQL Server 2008.</summary>
        public string Text { get; }

        /// <summary>Observação curta mostrada na dica.</summary>
        public string Note { get; }
    }

    /// <summary>
    /// Em bancos com versão/nível de compatibilidade antigo (ex.: SQL 2008, compat 100), ao digitar uma função moderna
    /// a extensão oferece o equivalente que funciona ali, em vez de simplesmente escondê-la.
    /// Sem equivalente possível (JSON, REGEXP_*, VECTOR...): a função continua escondida.
    /// </summary>
    public static class CompatibilityCatalog
    {
        private const string C = SnippetCatalog.CaretMarker;

        private static readonly Dictionary<string, CompatEquivalent> Map = Build(
            // 2012
            new CompatEquivalent("IIF", "CASE WHEN " + C + " THEN  ELSE  END", "IIF não existe: usa CASE WHEN."),
            new CompatEquivalent("CHOOSE", "CASE " + C + " WHEN 1 THEN  WHEN 2 THEN  END", "CHOOSE não existe: usa CASE."),
            new CompatEquivalent("CONCAT", "ISNULL(CAST(" + C + " AS nvarchar(max)), N'') + ISNULL(CAST( AS nvarchar(max)), N'')", "CONCAT não existe: + com ISNULL (CONCAT trata NULL como vazio)."),
            new CompatEquivalent("FORMAT", "CONVERT(varchar(10), " + C + ", 103)", "FORMAT não existe: CONVERT com estilo (103 = dd/mm/aaaa, 112 = aaaammdd, 120 = aaaa-mm-dd hh:mi:ss, 108 = hh:mi:ss)."),
            new CompatEquivalent("TRY_CONVERT", "CASE WHEN ISNUMERIC(" + C + ") = 1 THEN CONVERT(int, ) END", "TRY_CONVERT não existe: ISNUMERIC + CONVERT (para números; para datas use ISDATE)."),
            new CompatEquivalent("TRY_CAST", "CASE WHEN ISNUMERIC(" + C + ") = 1 THEN CAST( AS int) END", "TRY_CAST não existe: ISNUMERIC + CAST (para números; para datas use ISDATE)."),
            new CompatEquivalent("PARSE", "CONVERT(datetime, " + C + ", 103)", "PARSE não existe: CONVERT com estilo (103 = dd/mm/aaaa)."),
            new CompatEquivalent("TRY_PARSE", "CASE WHEN ISDATE(" + C + ") = 1 THEN CONVERT(datetime, , 103) END", "TRY_PARSE não existe: ISDATE + CONVERT."),
            new CompatEquivalent("EOMONTH", "DATEADD(DAY, -1, DATEADD(MONTH, DATEDIFF(MONTH, 0, " + C + ") + 1, 0))", "EOMONTH não existe: último dia do mês com DATEADD/DATEDIFF."),
            new CompatEquivalent("DATEFROMPARTS", "DATEADD(DAY, dia - 1, DATEADD(MONTH, mes - 1, DATEADD(YEAR, " + C + " - 1900, 0)))", "DATEFROMPARTS não existe: DATEADD a partir de 1900 (troque ano/mes/dia)."),
            new CompatEquivalent("LAG", "(SELECT TOP 1 x2.coluna FROM tabela x2 WHERE x2.ordem < x.ordem ORDER BY x2.ordem DESC)" + C, "LAG não existe: subconsulta TOP 1 (troque tabela/coluna/ordem)."),
            new CompatEquivalent("LEAD", "(SELECT TOP 1 x2.coluna FROM tabela x2 WHERE x2.ordem > x.ordem ORDER BY x2.ordem)" + C, "LEAD não existe: subconsulta TOP 1 (troque tabela/coluna/ordem)."),
            new CompatEquivalent("FIRST_VALUE", "(SELECT TOP 1 x2.coluna FROM tabela x2 WHERE x2.grupo = x.grupo ORDER BY x2.ordem)" + C, "FIRST_VALUE não existe: subconsulta TOP 1."),
            new CompatEquivalent("LAST_VALUE", "(SELECT TOP 1 x2.coluna FROM tabela x2 WHERE x2.grupo = x.grupo ORDER BY x2.ordem DESC)" + C, "LAST_VALUE não existe: subconsulta TOP 1."),
            new CompatEquivalent("THROW", "RAISERROR(" + C + ", 16, 1);", "THROW não existe: RAISERROR (severidade 16)."),
            // 2016
            new CompatEquivalent("STRING_SPLIT",
                "(SELECT LTRIM(RTRIM(i.x.value('.', 'nvarchar(4000)'))) AS value FROM (SELECT CAST('<i>' + REPLACE(" + C + ", ',', '</i><i>') + '</i>' AS xml) AS d) AS s CROSS APPLY s.d.nodes('/i') AS i(x))",
                "STRING_SPLIT não existe: divisão via XML (use em FROM/APPLY; o texto não pode ter < ou &; exige SET QUOTED_IDENTIFIER ON, padrão do SSMS)."),
            new CompatEquivalent("DROP TABLE IF EXISTS", "IF OBJECT_ID(N'" + C + "', N'U') IS NOT NULL\n    DROP TABLE ;", "DROP ... IF EXISTS não existe: IF OBJECT_ID(...)."),
            new CompatEquivalent("CREATE OR ALTER PROCEDURE", "CREATE PROCEDURE " + C, "CREATE OR ALTER não existe: CREATE (ou ALTER, se já existir)."),
            new CompatEquivalent("CREATE OR ALTER VIEW", "CREATE VIEW " + C, "CREATE OR ALTER não existe: CREATE (ou ALTER, se já existir)."),
            new CompatEquivalent("CREATE OR ALTER FUNCTION", "CREATE FUNCTION " + C, "CREATE OR ALTER não existe: CREATE (ou ALTER, se já existir)."),
            // 2017
            new CompatEquivalent("STRING_AGG",
                "STUFF((SELECT ', ' + " + C + " FROM  FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, '')",
                "STRING_AGG não existe: STUFF + FOR XML PATH (exige SET QUOTED_IDENTIFIER ON, padrão do SSMS)."),
            new CompatEquivalent("CONCAT_WS", "STUFF(ISNULL(', ' + " + C + ", '') + ISNULL(', ' + , ''), 1, 2, '')", "CONCAT_WS não existe: STUFF + ISNULL (troque ', ' pelo separador)."),
            new CompatEquivalent("TRIM", "LTRIM(RTRIM(" + C + "))", "TRIM não existe: LTRIM(RTRIM())."),
            new CompatEquivalent("TRANSLATE", "REPLACE(REPLACE(" + C + ", 'a', 'b'), 'c', 'd')", "TRANSLATE não existe: REPLACE encadeado."),
            // 2019
            new CompatEquivalent("APPROX_COUNT_DISTINCT", "COUNT(DISTINCT " + C + ")", "APPROX_COUNT_DISTINCT não existe: COUNT(DISTINCT) (exato)."),
            // 2022
            new CompatEquivalent("GREATEST", "(SELECT MAX(v) FROM (VALUES (" + C + "), ()) AS t(v))", "GREATEST não existe: MAX sobre VALUES."),
            new CompatEquivalent("LEAST", "(SELECT MIN(v) FROM (VALUES (" + C + "), ()) AS t(v))", "LEAST não existe: MIN sobre VALUES."),
            new CompatEquivalent("DATETRUNC", "DATEADD(MONTH, DATEDIFF(MONTH, 0, " + C + "), 0)", "DATETRUNC não existe: DATEADD/DATEDIFF (troque MONTH pela parte: YEAR, DAY, HOUR...)."),
            new CompatEquivalent("GENERATE_SERIES",
                "(SELECT TOP (" + C + ") ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS value FROM sys.all_objects a CROSS JOIN sys.all_objects b)",
                "GENERATE_SERIES não existe: ROW_NUMBER sobre sys.all_objects (1..N)."));

        private static Dictionary<string, CompatEquivalent> Build(params CompatEquivalent[] items)
        {
            var d = new Dictionary<string, CompatEquivalent>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in items) d[i.Name] = i;
            return d;
        }

        public static CompatEquivalent Find(string name) =>
            name != null && Map.TryGetValue(name, out var e) ? e : null;

        public static IEnumerable<CompatEquivalent> All => Map.Values;
    }
}
