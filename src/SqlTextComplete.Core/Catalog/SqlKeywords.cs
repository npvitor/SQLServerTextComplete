using System;
using System.Collections.Generic;
using System.Linq;

namespace SqlTextComplete.Core.Catalog
{
    public sealed class BuiltinFunction
    {
        public BuiltinFunction(string name, string signature, string description, bool noArgs = false, bool noParens = false)
        {
            Name = name;
            Signature = signature;
            Description = description;
            NoArgs = noArgs;
            NoParens = noParens;
        }

        public string Name { get; }
        public string Signature { get; }
        public string Description { get; }
        /// <summary>Função sem argumentos: insere "NOME()" completo.</summary>
        public bool NoArgs { get; }
        /// <summary>Usada sem parênteses (CURRENT_TIMESTAMP, CURRENT_USER...).</summary>
        public bool NoParens { get; }
    }

    public static class SqlKeywords
    {
        /// <summary>Palavras reservadas do T-SQL (não podem ser alias sem colchetes).</summary>
        public static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ADD","ALL","ALTER","AND","ANY","AS","ASC","AUTHORIZATION","BACKUP","BEGIN","BETWEEN","BREAK","BROWSE",
            "BULK","BY","CASCADE","CASE","CHECK","CHECKPOINT","CLOSE","CLUSTERED","COALESCE","COLLATE","COLUMN",
            "COMMIT","COMPUTE","CONSTRAINT","CONTAINS","CONTAINSTABLE","CONTINUE","CONVERT","CREATE","CROSS",
            "CURRENT","CURRENT_DATE","CURRENT_TIME","CURRENT_TIMESTAMP","CURRENT_USER","CURSOR","DATABASE","DBCC",
            "DEALLOCATE","DECLARE","DEFAULT","DELETE","DENY","DESC","DISK","DISTINCT","DISTRIBUTED","DOUBLE","DROP",
            "DUMP","ELSE","END","ERRLVL","ESCAPE","EXCEPT","EXEC","EXECUTE","EXISTS","EXIT","EXTERNAL","FETCH","FILE",
            "FILLFACTOR","FOR","FOREIGN","FREETEXT","FREETEXTTABLE","FROM","FULL","FUNCTION","GOTO","GRANT","GROUP",
            "HAVING","HOLDLOCK","IDENTITY","IDENTITY_INSERT","IDENTITYCOL","IF","IN","INDEX","INNER","INSERT",
            "INTERSECT","INTO","IS","JOIN","KEY","KILL","LEFT","LIKE","LINENO","LOAD","MERGE","NATIONAL","NOCHECK",
            "NONCLUSTERED","NOT","NULL","NULLIF","OF","OFF","OFFSETS","ON","OPEN","OPENDATASOURCE","OPENQUERY",
            "OPENROWSET","OPENXML","OPTION","OR","ORDER","OUTER","OVER","PERCENT","PIVOT","PLAN","PRECISION",
            "PRIMARY","PRINT","PROC","PROCEDURE","PUBLIC","RAISERROR","READ","READTEXT","RECONFIGURE","REFERENCES",
            "REPLICATION","RESTORE","RESTRICT","RETURN","REVERT","REVOKE","RIGHT","ROLLBACK","ROWCOUNT","ROWGUIDCOL",
            "RULE","SAVE","SCHEMA","SECURITYAUDIT","SELECT","SEMANTICKEYPHRASETABLE",
            "SEMANTICSIMILARITYDETAILSTABLE","SEMANTICSIMILARITYTABLE","SESSION_USER","SET","SETUSER","SHUTDOWN",
            "SOME","STATISTICS","SYSTEM_USER","TABLE","TABLESAMPLE","TEXTSIZE","THEN","TO","TOP","TRAN","TRANSACTION",
            "TRIGGER","TRUNCATE","TRY_CONVERT","TSEQUAL","UNION","UNIQUE","UNPIVOT","UPDATE","UPDATETEXT","USE","USER",
            "VALUES","VARYING","VIEW","WAITFOR","WHEN","WHERE","WHILE","WITH","WITHIN","WRITETEXT",
        };

        /// <summary>Não reservadas oficialmente, mas nunca são alias logo após uma tabela (só para essa heurística).</summary>
        private static readonly string[] NeverAliasWords =
        {
            "OUTPUT","APPLY","OFFSET","ROWS","NEXT","ONLY","GO","THROW","TRY","CATCH","USING","MATCHED","WINDOW","QUALIFY"
        };

        /// <summary>Palavras que não podem ser alias implícito de tabela (reservadas + <see cref="NeverAliasWords"/>).</summary>
        public static readonly HashSet<string> NotAlias = new HashSet<string>(Reserved.Concat(NeverAliasWords), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Palavras NÃO reservadas que podem ter a caixa ajustada (formatador e digitação). Lista conservadora:
        /// só termos que praticamente nunca são nomes de coluna/tabela. Palavras como Type, Owner, Level, Path,
        /// First, Last, Rows, Next, Partition ficam de fora de propósito (são nomes comuns em bancos reais).
        /// </summary>
        public static readonly HashSet<string> SafeNonReservedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "APPLY","NOCOUNT","XACT_ABORT","TRY","CATCH","THROW","RETURNS","ANSI_NULLS","QUOTED_IDENTIFIER",
            "IDENTITY_INSERT","LOCK_TIMEOUT","MAXRECURSION","SCHEMABINDING","RECOMPILE","NOLOCK","FAST_FORWARD",
            "FORWARD_ONLY","READ_ONLY","WITHOUT_ARRAY_WRAPPER","INCLUDE_NULL_VALUES","UNCOMMITTED","ISOLATION","GO"
        };

        /// <summary>Palavra cuja caixa pode ser trocada sem risco (reservada ou da lista segura).</summary>
        public static bool IsCaseInsensitiveKeyword(string word) =>
            word != null && (Reserved.Contains(word) || SafeNonReservedKeywords.Contains(word));

        /// <summary>Palavras-chave sugeridas (inclui combinações comuns).</summary>
        public static readonly string[] Keywords =
        {
            "ADD","ALL","ALTER","ALTER TABLE","ALTER PROCEDURE","ALTER VIEW","ALTER FUNCTION","AND","ANY","APPLY","AS","ASC",
            "BEGIN","BEGIN TRAN","BEGIN TRANSACTION","BEGIN TRY","BEGIN CATCH","BETWEEN","BREAK","BY",
            "CASCADE","CASE","CATCH","CHECK","CLOSE","CLUSTERED","COLLATE","COLUMN","COMMIT","COMMIT TRAN",
            "COMMIT TRANSACTION","CONSTRAINT","CONTINUE","CREATE","CREATE TABLE","CREATE PROCEDURE","CREATE VIEW",
            "CREATE FUNCTION","CREATE INDEX","CREATE OR ALTER","CREATE OR ALTER PROCEDURE","CREATE OR ALTER VIEW",
            "CREATE OR ALTER FUNCTION","CREATE TRIGGER","CROSS","CROSS APPLY","CROSS JOIN","CURSOR",
            "DATABASE","DEALLOCATE","DECLARE","DEFAULT","DELETE","DELETE FROM","DENY","DESC","DISTINCT","DROP",
            "DROP TABLE","DROP TABLE IF EXISTS","DROP PROCEDURE","DROP VIEW","DROP FUNCTION","DROP INDEX",
            "ELSE","END","END TRY","END CATCH","ESCAPE","EXCEPT","EXEC","EXECUTE","EXISTS",
            "FETCH","FETCH NEXT","FOR","FOR JSON PATH","FOR XML PATH","FOREIGN KEY","FROM","FULL","FULL OUTER JOIN","FUNCTION",
            "GO","GOTO","GRANT","GROUP BY",
            "HAVING","HOLDLOCK",
            "IDENTITY","IDENTITY_INSERT","IF","IF EXISTS","IF NOT EXISTS","IN","INDEX","INNER","INNER JOIN","INSERT",
            "INSERT INTO","INTERSECT","INTO","IS","IS NULL","IS NOT NULL",
            "JOIN","KEY","LEFT","LEFT JOIN","LEFT OUTER JOIN","LIKE",
            "MATCHED","MERGE","NEXT","NOCOUNT","NOLOCK","NONCLUSTERED","NOT","NOT EXISTS","NOT IN","NOT LIKE","NOT NULL","NULL",
            "OFF","OFFSET","ON","ONLY","OPEN","OPTION","OR","ORDER BY","OUTER","OUTER APPLY","OUTPUT","OVER",
            "PARTITION BY","PERCENT","PIVOT","PRIMARY KEY","PRINT","PROCEDURE",
            "RAISERROR","READ UNCOMMITTED","RECOMPILE","REFERENCES","RETURN","RETURNS","REVOKE","RIGHT","RIGHT JOIN",
            "RIGHT OUTER JOIN","ROLLBACK","ROLLBACK TRAN","ROLLBACK TRANSACTION","ROWS","SCHEMA","SELECT","SELECT TOP",
            "SET","SET NOCOUNT ON","SET XACT_ABORT ON","SET TRANSACTION ISOLATION LEVEL","TABLE","THEN","THROW","TIES","TO","TOP",
            "TRAN","TRANSACTION","TRIGGER","TRUNCATE TABLE","TRY",
            "UNION","UNION ALL","UNIQUE","UNPIVOT","UPDATE","USE","USING",
            "VALUES","VIEW","WAITFOR DELAY","WHEN","WHEN MATCHED THEN","WHEN NOT MATCHED THEN","WHERE","WHILE","WITH","WITH (NOLOCK)",
            "WITHIN GROUP","XACT_ABORT"
        };

        /// <summary>Palavras que aparecem logo depois de uma fonte de tabela (FROM t a |).</summary>
        public static readonly string[] AfterTableSourceKeywords =
        {
            "AS","WHERE","INNER JOIN","LEFT JOIN","LEFT OUTER JOIN","RIGHT JOIN","FULL OUTER JOIN","CROSS JOIN",
            "CROSS APPLY","OUTER APPLY","JOIN","ON","GROUP BY","ORDER BY","HAVING","UNION","UNION ALL","EXCEPT",
            "INTERSECT","WITH (NOLOCK)","OPTION","FOR JSON PATH","FOR XML PATH","PIVOT","UNPIVOT","SET","OUTPUT",
            "VALUES","SELECT","EXEC","DEFAULT VALUES"
        };

        /// <summary>Palavras que aparecem depois de uma expressão (WHERE a = 1 |).</summary>
        public static readonly string[] AfterExpressionKeywords =
        {
            "AND","OR","AS","FROM","WHERE","GROUP BY","ORDER BY","HAVING","ASC","DESC","IS NULL","IS NOT NULL","IN",
            "NOT IN","LIKE","NOT LIKE","BETWEEN","THEN","ELSE","END","WHEN","INTO","UNION","UNION ALL","EXCEPT",
            "INTERSECT","OVER","COLLATE","INNER JOIN","LEFT JOIN","JOIN","ON","OFFSET","ROWS","FETCH NEXT","ONLY",
            "OPTION","FOR JSON PATH","FOR XML PATH","SELECT","SET","EXEC","DECLARE","IF","BEGIN","RETURN","PRINT",
            "INSERT INTO","UPDATE","DELETE FROM","WITH"
        };

        public static readonly string[] TableHints =
        {
            "NOLOCK","READUNCOMMITTED","READCOMMITTED","REPEATABLEREAD","SERIALIZABLE","UPDLOCK","ROWLOCK","PAGLOCK",
            "TABLOCK","TABLOCKX","XLOCK","HOLDLOCK","READPAST","NOWAIT","INDEX","FORCESEEK","FORCESCAN","SNAPSHOT"
        };

        public static readonly string[] DataTypes =
        {
            "bigint","binary","bit","char","date","datetime","datetime2","datetimeoffset","decimal","float",
            "geography","geometry","hierarchyid","image","int","json","money","nchar","ntext","numeric","nvarchar",
            "nvarchar(max)","real","rowversion","smalldatetime","smallint","smallmoney","sql_variant","sysname","table",
            "text","time","timestamp","tinyint","uniqueidentifier","varbinary","varbinary(max)","varchar","varchar(max)",
            "vector","xml","cursor"
        };

        public static readonly string[] SystemVariables =
        {
            "@@CONNECTIONS","@@CPU_BUSY","@@CURSOR_ROWS","@@DATEFIRST","@@DBTS","@@ERROR","@@FETCH_STATUS","@@IDENTITY",
            "@@IDLE","@@IO_BUSY","@@LANGID","@@LANGUAGE","@@LOCK_TIMEOUT","@@MAX_CONNECTIONS","@@MAX_PRECISION",
            "@@NESTLEVEL","@@OPTIONS","@@PACKET_ERRORS","@@PROCID","@@REMSERVER","@@ROWCOUNT","@@SERVERNAME",
            "@@SERVICENAME","@@SPID","@@TEXTSIZE","@@TRANCOUNT","@@VERSION"
        };

        public static readonly BuiltinFunction[] Functions =
        {
            // Agregação
            new BuiltinFunction("COUNT", "COUNT ( { [ ALL | DISTINCT ] expression | * } )", "Número de linhas do grupo."),
            new BuiltinFunction("COUNT_BIG", "COUNT_BIG ( { [ ALL | DISTINCT ] expression | * } )", "COUNT retornando bigint."),
            new BuiltinFunction("SUM", "SUM ( [ ALL | DISTINCT ] expression )", "Soma dos valores."),
            new BuiltinFunction("AVG", "AVG ( [ ALL | DISTINCT ] expression )", "Média dos valores."),
            new BuiltinFunction("MIN", "MIN ( expression )", "Menor valor."),
            new BuiltinFunction("MAX", "MAX ( expression )", "Maior valor."),
            new BuiltinFunction("STRING_AGG", "STRING_AGG ( expression, separator ) [ WITHIN GROUP ( ORDER BY ... ) ]", "Concatena valores com separador."),
            new BuiltinFunction("STDEV", "STDEV ( expression )", "Desvio padrão."),
            new BuiltinFunction("VAR", "VAR ( expression )", "Variância."),
            new BuiltinFunction("APPROX_COUNT_DISTINCT", "APPROX_COUNT_DISTINCT ( expression )", "Contagem distinta aproximada."),
            new BuiltinFunction("GROUPING", "GROUPING ( column )", "Indica se a coluna está agregada (ROLLUP/CUBE)."),
            // Janela
            new BuiltinFunction("ROW_NUMBER", "ROW_NUMBER() OVER ( [PARTITION BY ...] ORDER BY ... )", "Número sequencial da linha."),
            new BuiltinFunction("RANK", "RANK() OVER ( ... )", "Classificação com lacunas."),
            new BuiltinFunction("DENSE_RANK", "DENSE_RANK() OVER ( ... )", "Classificação sem lacunas."),
            new BuiltinFunction("NTILE", "NTILE ( n ) OVER ( ... )", "Divide em n grupos."),
            new BuiltinFunction("LAG", "LAG ( expression [, offset [, default ] ] ) OVER ( ... )", "Valor da linha anterior."),
            new BuiltinFunction("LEAD", "LEAD ( expression [, offset [, default ] ] ) OVER ( ... )", "Valor da próxima linha."),
            new BuiltinFunction("FIRST_VALUE", "FIRST_VALUE ( expression ) OVER ( ... )", "Primeiro valor da janela."),
            new BuiltinFunction("LAST_VALUE", "LAST_VALUE ( expression ) OVER ( ... )", "Último valor da janela."),
            // Conversão / lógica
            new BuiltinFunction("CAST", "CAST ( expression AS data_type [ ( length ) ] )", "Converte para outro tipo."),
            new BuiltinFunction("CONVERT", "CONVERT ( data_type [ ( length ) ], expression [, style ] )", "Converte para outro tipo com estilo."),
            new BuiltinFunction("TRY_CAST", "TRY_CAST ( expression AS data_type )", "CAST que retorna NULL em caso de falha."),
            new BuiltinFunction("TRY_CONVERT", "TRY_CONVERT ( data_type, expression [, style ] )", "CONVERT que retorna NULL em caso de falha."),
            new BuiltinFunction("PARSE", "PARSE ( string AS data_type [ USING culture ] )", "Converte string usando cultura."),
            new BuiltinFunction("TRY_PARSE", "TRY_PARSE ( string AS data_type [ USING culture ] )", "PARSE que retorna NULL em caso de falha."),
            new BuiltinFunction("ISNULL", "ISNULL ( check_expression, replacement_value )", "Substitui NULL."),
            new BuiltinFunction("COALESCE", "COALESCE ( expression [, ...n ] )", "Primeiro valor não nulo."),
            new BuiltinFunction("NULLIF", "NULLIF ( expression, expression )", "NULL se as expressões forem iguais."),
            new BuiltinFunction("IIF", "IIF ( boolean_expression, true_value, false_value )", "If inline."),
            new BuiltinFunction("CHOOSE", "CHOOSE ( index, val_1, val_2 [, ...n ] )", "Escolhe pelo índice."),
            new BuiltinFunction("GREATEST", "GREATEST ( expression1 [, ...expressionN ] )", "Maior valor da lista."),
            new BuiltinFunction("LEAST", "LEAST ( expression1 [, ...expressionN ] )", "Menor valor da lista."),
            // Texto
            new BuiltinFunction("LEN", "LEN ( string_expression )", "Tamanho da string (sem espaços finais)."),
            new BuiltinFunction("DATALENGTH", "DATALENGTH ( expression )", "Tamanho em bytes."),
            new BuiltinFunction("LEFT", "LEFT ( character_expression, integer_expression )", "Parte esquerda da string."),
            new BuiltinFunction("RIGHT", "RIGHT ( character_expression, integer_expression )", "Parte direita da string."),
            new BuiltinFunction("SUBSTRING", "SUBSTRING ( expression, start, length )", "Parte da string."),
            new BuiltinFunction("CHARINDEX", "CHARINDEX ( expressionToFind, expressionToSearch [, start_location ] )", "Posição de uma substring."),
            new BuiltinFunction("PATINDEX", "PATINDEX ( '%pattern%', expression )", "Posição de um padrão."),
            new BuiltinFunction("REPLACE", "REPLACE ( string_expression, string_pattern, string_replacement )", "Substitui ocorrências."),
            new BuiltinFunction("REPLICATE", "REPLICATE ( string_expression, integer_expression )", "Repete a string."),
            new BuiltinFunction("REVERSE", "REVERSE ( string_expression )", "Inverte a string."),
            new BuiltinFunction("STUFF", "STUFF ( character_expression, start, length, replace_with_expression )", "Insere string dentro de outra."),
            new BuiltinFunction("UPPER", "UPPER ( character_expression )", "Maiúsculas."),
            new BuiltinFunction("LOWER", "LOWER ( character_expression )", "Minúsculas."),
            new BuiltinFunction("LTRIM", "LTRIM ( character_expression [, characters ] )", "Remove espaços à esquerda."),
            new BuiltinFunction("RTRIM", "RTRIM ( character_expression [, characters ] )", "Remove espaços à direita."),
            new BuiltinFunction("TRIM", "TRIM ( [ characters FROM ] string )", "Remove espaços nas pontas."),
            new BuiltinFunction("CONCAT", "CONCAT ( string_value1, string_value2 [, string_valueN ] )", "Concatena strings."),
            new BuiltinFunction("CONCAT_WS", "CONCAT_WS ( separator, argument1, argument2 [, argumentN ] )", "Concatena com separador."),
            new BuiltinFunction("FORMAT", "FORMAT ( value, format [, culture ] )", "Formata valor como string."),
            new BuiltinFunction("STRING_SPLIT", "STRING_SPLIT ( string, separator [, enable_ordinal ] )", "Divide string em linhas."),
            new BuiltinFunction("TRANSLATE", "TRANSLATE ( inputString, characters, translations )", "Troca caracteres."),
            new BuiltinFunction("QUOTENAME", "QUOTENAME ( 'character_string' [, 'quote_character' ] )", "Delimita identificador."),
            new BuiltinFunction("CHAR", "CHAR ( integer_expression )", "Caractere do código."),
            new BuiltinFunction("NCHAR", "NCHAR ( integer_expression )", "Caractere Unicode do código."),
            new BuiltinFunction("ASCII", "ASCII ( character_expression )", "Código ASCII."),
            new BuiltinFunction("UNICODE", "UNICODE ( 'ncharacter_expression' )", "Código Unicode."),
            new BuiltinFunction("SPACE", "SPACE ( integer_expression )", "String de espaços."),
            new BuiltinFunction("STR", "STR ( float_expression [, length [, decimal ] ] )", "Número para string."),
            new BuiltinFunction("SOUNDEX", "SOUNDEX ( character_expression )", "Código fonético."),
            new BuiltinFunction("REGEXP_LIKE", "REGEXP_LIKE ( string, pattern [, flags ] )", "Testa expressão regular (SQL 2025)."),
            new BuiltinFunction("REGEXP_REPLACE", "REGEXP_REPLACE ( string, pattern [, replacement [, start [, occurrence [, flags ] ] ] ] )", "Substitui por regex (SQL 2025)."),
            new BuiltinFunction("REGEXP_SUBSTR", "REGEXP_SUBSTR ( string, pattern [, start [, occurrence [, flags [, group ] ] ] ] )", "Extrai por regex (SQL 2025)."),
            new BuiltinFunction("REGEXP_INSTR", "REGEXP_INSTR ( string, pattern [, start [, occurrence [, return_option [, flags [, group ] ] ] ] ] )", "Posição por regex (SQL 2025)."),
            new BuiltinFunction("REGEXP_COUNT", "REGEXP_COUNT ( string, pattern [, start [, flags ] ] )", "Conta ocorrências de regex (SQL 2025)."),
            // Data/hora
            new BuiltinFunction("GETDATE", "GETDATE ( )", "Data/hora atual (datetime).", noArgs: true),
            new BuiltinFunction("GETUTCDATE", "GETUTCDATE ( )", "Data/hora UTC atual.", noArgs: true),
            new BuiltinFunction("SYSDATETIME", "SYSDATETIME ( )", "Data/hora atual (datetime2).", noArgs: true),
            new BuiltinFunction("SYSUTCDATETIME", "SYSUTCDATETIME ( )", "Data/hora UTC (datetime2).", noArgs: true),
            new BuiltinFunction("SYSDATETIMEOFFSET", "SYSDATETIMEOFFSET ( )", "Data/hora com fuso.", noArgs: true),
            new BuiltinFunction("CURRENT_TIMESTAMP", "CURRENT_TIMESTAMP", "Data/hora atual (ANSI).", noParens: true),
            new BuiltinFunction("CURRENT_DATE", "CURRENT_DATE", "Data atual (ANSI).", noParens: true),
            new BuiltinFunction("DATEADD", "DATEADD ( datepart, number, date )", "Soma intervalo a uma data."),
            new BuiltinFunction("DATEDIFF", "DATEDIFF ( datepart, startdate, enddate )", "Diferença entre datas."),
            new BuiltinFunction("DATEDIFF_BIG", "DATEDIFF_BIG ( datepart, startdate, enddate )", "Diferença entre datas (bigint)."),
            new BuiltinFunction("DATEPART", "DATEPART ( datepart, date )", "Parte da data (int)."),
            new BuiltinFunction("DATENAME", "DATENAME ( datepart, date )", "Parte da data (texto)."),
            new BuiltinFunction("DATEFROMPARTS", "DATEFROMPARTS ( year, month, day )", "Monta uma data."),
            new BuiltinFunction("DATETIME2FROMPARTS", "DATETIME2FROMPARTS ( year, month, day, hour, minute, seconds, fractions, precision )", "Monta um datetime2."),
            new BuiltinFunction("DATETRUNC", "DATETRUNC ( datepart, date )", "Trunca a data."),
            new BuiltinFunction("DATE_BUCKET", "DATE_BUCKET ( datepart, number, date [, origin ] )", "Agrupa datas em intervalos."),
            new BuiltinFunction("EOMONTH", "EOMONTH ( start_date [, month_to_add ] )", "Último dia do mês."),
            new BuiltinFunction("YEAR", "YEAR ( date )", "Ano."),
            new BuiltinFunction("MONTH", "MONTH ( date )", "Mês."),
            new BuiltinFunction("DAY", "DAY ( date )", "Dia."),
            new BuiltinFunction("ISDATE", "ISDATE ( expression )", "Verifica se é data válida."),
            new BuiltinFunction("SWITCHOFFSET", "SWITCHOFFSET ( datetimeoffset_expression, timezoneoffset_expression )", "Troca fuso."),
            new BuiltinFunction("TODATETIMEOFFSET", "TODATETIMEOFFSET ( datetime_expression, timezoneoffset_expression )", "Converte para datetimeoffset."),
            // Matemática
            new BuiltinFunction("ABS", "ABS ( numeric_expression )", "Valor absoluto."),
            new BuiltinFunction("CEILING", "CEILING ( numeric_expression )", "Arredonda para cima."),
            new BuiltinFunction("FLOOR", "FLOOR ( numeric_expression )", "Arredonda para baixo."),
            new BuiltinFunction("ROUND", "ROUND ( numeric_expression, length [, function ] )", "Arredonda."),
            new BuiltinFunction("POWER", "POWER ( float_expression, y )", "Potência."),
            new BuiltinFunction("SQRT", "SQRT ( float_expression )", "Raiz quadrada."),
            new BuiltinFunction("SQUARE", "SQUARE ( float_expression )", "Quadrado."),
            new BuiltinFunction("SIGN", "SIGN ( numeric_expression )", "Sinal."),
            new BuiltinFunction("RAND", "RAND ( [ seed ] )", "Número aleatório."),
            new BuiltinFunction("PI", "PI ( )", "Constante PI.", noArgs: true),
            new BuiltinFunction("LOG", "LOG ( float_expression [, base ] )", "Logaritmo."),
            new BuiltinFunction("EXP", "EXP ( float_expression )", "Exponencial."),
            // Sistema / metadados
            new BuiltinFunction("NEWID", "NEWID ( )", "Novo uniqueidentifier.", noArgs: true),
            new BuiltinFunction("NEWSEQUENTIALID", "NEWSEQUENTIALID ( )", "GUID sequencial (somente DEFAULT).", noArgs: true),
            new BuiltinFunction("SCOPE_IDENTITY", "SCOPE_IDENTITY ( )", "Último identity do escopo.", noArgs: true),
            new BuiltinFunction("IDENT_CURRENT", "IDENT_CURRENT ( 'table_or_view' )", "Último identity da tabela."),
            new BuiltinFunction("OBJECT_ID", "OBJECT_ID ( '[ database_name . [ schema_name ] . | schema_name . ] object_name' [, 'object_type' ] )", "Id do objeto."),
            new BuiltinFunction("OBJECT_NAME", "OBJECT_NAME ( object_id [, database_id ] )", "Nome do objeto."),
            new BuiltinFunction("OBJECT_SCHEMA_NAME", "OBJECT_SCHEMA_NAME ( object_id [, database_id ] )", "Schema do objeto."),
            new BuiltinFunction("SCHEMA_NAME", "SCHEMA_NAME ( [ schema_id ] )", "Nome do schema."),
            new BuiltinFunction("DB_NAME", "DB_NAME ( [ database_id ] )", "Nome do banco."),
            new BuiltinFunction("DB_ID", "DB_ID ( [ 'database_name' ] )", "Id do banco."),
            new BuiltinFunction("COL_NAME", "COL_NAME ( table_id, column_id )", "Nome da coluna."),
            new BuiltinFunction("COL_LENGTH", "COL_LENGTH ( 'table', 'column' )", "Tamanho da coluna."),
            new BuiltinFunction("COLUMNPROPERTY", "COLUMNPROPERTY ( id, column, property )", "Propriedade da coluna."),
            new BuiltinFunction("OBJECTPROPERTY", "OBJECTPROPERTY ( id, property )", "Propriedade do objeto."),
            new BuiltinFunction("TYPE_NAME", "TYPE_NAME ( type_id )", "Nome do tipo."),
            new BuiltinFunction("SUSER_SNAME", "SUSER_SNAME ( [ server_user_sid ] )", "Login atual."),
            new BuiltinFunction("SUSER_NAME", "SUSER_NAME ( [ server_user_id ] )", "Login."),
            new BuiltinFunction("USER_NAME", "USER_NAME ( [ id ] )", "Usuário do banco."),
            new BuiltinFunction("HOST_NAME", "HOST_NAME ( )", "Nome da estação.", noArgs: true),
            new BuiltinFunction("APP_NAME", "APP_NAME ( )", "Nome da aplicação.", noArgs: true),
            new BuiltinFunction("SERVERPROPERTY", "SERVERPROPERTY ( 'propertyname' )", "Propriedade do servidor."),
            new BuiltinFunction("DATABASEPROPERTYEX", "DATABASEPROPERTYEX ( database, property )", "Propriedade do banco."),
            new BuiltinFunction("ERROR_MESSAGE", "ERROR_MESSAGE ( )", "Mensagem do erro (CATCH).", noArgs: true),
            new BuiltinFunction("ERROR_NUMBER", "ERROR_NUMBER ( )", "Número do erro (CATCH).", noArgs: true),
            new BuiltinFunction("ERROR_LINE", "ERROR_LINE ( )", "Linha do erro (CATCH).", noArgs: true),
            new BuiltinFunction("ERROR_PROCEDURE", "ERROR_PROCEDURE ( )", "Procedure do erro (CATCH).", noArgs: true),
            new BuiltinFunction("ERROR_SEVERITY", "ERROR_SEVERITY ( )", "Severidade do erro (CATCH).", noArgs: true),
            new BuiltinFunction("ERROR_STATE", "ERROR_STATE ( )", "Estado do erro (CATCH).", noArgs: true),
            new BuiltinFunction("XACT_STATE", "XACT_STATE ( )", "Estado da transação.", noArgs: true),
            new BuiltinFunction("ISNUMERIC", "ISNUMERIC ( expression )", "Verifica se é numérico."),
            new BuiltinFunction("ISJSON", "ISJSON ( expression [, json_type_constraint ] )", "Verifica JSON válido."),
            new BuiltinFunction("JSON_VALUE", "JSON_VALUE ( expression, path )", "Valor escalar de JSON."),
            new BuiltinFunction("JSON_QUERY", "JSON_QUERY ( expression [, path ] )", "Objeto/array de JSON."),
            new BuiltinFunction("JSON_MODIFY", "JSON_MODIFY ( expression, path, newValue )", "Altera JSON."),
            new BuiltinFunction("JSON_OBJECT", "JSON_OBJECT ( [ key : value [, ...] ] )", "Cria objeto JSON."),
            new BuiltinFunction("JSON_ARRAY", "JSON_ARRAY ( [ value [, ...] ] )", "Cria array JSON."),
            new BuiltinFunction("JSON_OBJECTAGG", "JSON_OBJECTAGG ( key : value )", "Agrega em objeto JSON."),
            new BuiltinFunction("JSON_ARRAYAGG", "JSON_ARRAYAGG ( value [ ORDER BY ... ] )", "Agrega em array JSON."),
            new BuiltinFunction("JSON_CONTAINS", "JSON_CONTAINS ( target, search_value [, path ] )", "Verifica valor no JSON (SQL 2025)."),
            new BuiltinFunction("OPENJSON", "OPENJSON ( jsonExpression [, path ] ) [ WITH ( ... ) ]", "Lê JSON como linhas."),
            new BuiltinFunction("OPENQUERY", "OPENQUERY ( linked_server, 'query' )", "Consulta em servidor vinculado."),
            new BuiltinFunction("OPENROWSET", "OPENROWSET ( ... )", "Fonte de dados ad hoc."),
            new BuiltinFunction("HASHBYTES", "HASHBYTES ( 'algorithm', input )", "Hash."),
            new BuiltinFunction("CHECKSUM", "CHECKSUM ( * | expression [, ...n ] )", "Checksum."),
            new BuiltinFunction("COMPRESS", "COMPRESS ( expression )", "Compacta (GZIP)."),
            new BuiltinFunction("DECOMPRESS", "DECOMPRESS ( expression )", "Descompacta (GZIP)."),
            new BuiltinFunction("GENERATE_SERIES", "GENERATE_SERIES ( start, stop [, step ] )", "Série de números."),
            new BuiltinFunction("VECTOR_DISTANCE", "VECTOR_DISTANCE ( distance_metric, vector1, vector2 )", "Distância entre vetores (SQL 2025)."),
            new BuiltinFunction("AI_GENERATE_EMBEDDINGS", "AI_GENERATE_EMBEDDINGS ( source USE MODEL model_identifier )", "Gera embeddings (SQL 2025)."),
            new BuiltinFunction("CURRENT_USER", "CURRENT_USER", "Usuário atual.", noParens: true),
            new BuiltinFunction("SESSION_USER", "SESSION_USER", "Usuário da sessão.", noParens: true),
            new BuiltinFunction("SYSTEM_USER", "SYSTEM_USER", "Login atual.", noParens: true),
        };

        /// <summary>
        /// Versão principal mínima do SQL Server para funções, palavras-chave e tipos que não existem no 2008 (10).
        /// 11 = 2012, 12 = 2014, 13 = 2016, 14 = 2017, 15 = 2019, 16 = 2022, 17 = 2025. Ausente = 2008 ou anterior.
        /// </summary>
        private static readonly Dictionary<string, int> MinVersions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            // 2012
            ["IIF"] = 11, ["CHOOSE"] = 11, ["CONCAT"] = 11, ["FORMAT"] = 11, ["TRY_CAST"] = 11, ["TRY_CONVERT"] = 11,
            ["PARSE"] = 11, ["TRY_PARSE"] = 11, ["EOMONTH"] = 11, ["DATEFROMPARTS"] = 11, ["DATETIME2FROMPARTS"] = 11,
            ["LAG"] = 11, ["LEAD"] = 11, ["FIRST_VALUE"] = 11, ["LAST_VALUE"] = 11,
            ["THROW"] = 11, ["OFFSET"] = 11, ["ONLY"] = 11,
            // 2016
            ["STRING_SPLIT"] = 13, ["DATEDIFF_BIG"] = 13, ["ISJSON"] = 13, ["JSON_VALUE"] = 13, ["JSON_QUERY"] = 13,
            ["JSON_MODIFY"] = 13, ["OPENJSON"] = 13, ["COMPRESS"] = 13, ["DECOMPRESS"] = 13,
            ["DROP TABLE IF EXISTS"] = 13, ["CREATE OR ALTER"] = 13, ["CREATE OR ALTER PROCEDURE"] = 13,
            ["CREATE OR ALTER VIEW"] = 13, ["CREATE OR ALTER FUNCTION"] = 13, ["FOR JSON PATH"] = 13,
            // 2017
            ["STRING_AGG"] = 14, ["CONCAT_WS"] = 14, ["TRANSLATE"] = 14, ["TRIM"] = 14, ["WITHIN GROUP"] = 14,
            // 2019
            ["APPROX_COUNT_DISTINCT"] = 15,
            // 2022
            ["GREATEST"] = 16, ["LEAST"] = 16, ["DATETRUNC"] = 16, ["DATE_BUCKET"] = 16, ["GENERATE_SERIES"] = 16,
            ["JSON_OBJECT"] = 16, ["JSON_ARRAY"] = 16,
            // 2025
            ["REGEXP_LIKE"] = 17, ["REGEXP_REPLACE"] = 17, ["REGEXP_SUBSTR"] = 17, ["REGEXP_INSTR"] = 17, ["REGEXP_COUNT"] = 17,
            ["JSON_OBJECTAGG"] = 17, ["JSON_ARRAYAGG"] = 17, ["JSON_CONTAINS"] = 17, ["VECTOR_DISTANCE"] = 17,
            ["AI_GENERATE_EMBEDDINGS"] = 17, ["CURRENT_DATE"] = 17, ["json"] = 17, ["vector"] = 17,
        };

        /// <summary>Existe nesta versão? (null = versão desconhecida: tudo é sugerido)</summary>
        public static bool IsAvailable(string word, int? version) =>
            version == null || word == null || !MinVersions.TryGetValue(word, out var min) || version.Value >= min;

        private static Dictionary<string, BuiltinFunction> _functionsByName;

        public static BuiltinFunction FindFunction(string name)
        {
            if (_functionsByName == null)
            {
                var d = new Dictionary<string, BuiltinFunction>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in Functions) d[f.Name] = f;
                _functionsByName = d;
            }
            return name != null && _functionsByName.TryGetValue(name, out var fn) ? fn : null;
        }
    }
}
