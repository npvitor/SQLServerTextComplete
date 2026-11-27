using System.Collections.Generic;
using System.Linq;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Formatting;
using SqlTextComplete.Core.Metadata;
using SqlTextComplete.Core.Parsing;
using Xunit;

namespace SqlTextComplete.Core.Tests
{
    /// <summary>Regressões dos achados da revisão de código.</summary>
    public class ReviewRegressionTests
    {
        private static CompletionResult Complete(string textWithCaret, IMetadataProvider md = null)
        {
            int caret = textWithCaret.IndexOf('|');
            var text = textWithCaret.Remove(caret, 1);
            return new CompletionEngine().GetCompletions(text, caret, md ?? TestData.Provider());
        }

        // #1 OPTION (USE HINT/PLAN) não troca o banco
        [Theory]
        [InlineData("USE Loja;\nSELECT * FROM t OPTION (USE HINT('FORCE_LEGACY_CARDINALITY_ESTIMATION'));\nSELECT * FROM ")]
        [InlineData("USE Loja\nSELECT * FROM t OPTION (RECOMPILE, USE PLAN N'<xml/>')\nSELECT * FROM ")]
        public void UseHintOrPlan_DoesNotChangeDatabase(string text)
        {
            Assert.Equal("Loja", ScriptAnalyzer.FindUseDatabase(text, text.Length));
        }

        // #2 colunas repetidas numa fonte do JOIN não derrubam a completação
        [Fact]
        public void JoinOn_WithDuplicateColumnNames_DoesNotThrow()
        {
            var r = Complete("SELECT * FROM (SELECT o.OrderId, i.OrderId FROM Orders o JOIN sales.OrderItems i ON i.OrderId = o.OrderId) x JOIN Orders o2 ON |");
            Assert.NotEmpty(r.Items);
            Assert.Contains(r.Items, i => i.Kind == SqlCompletionKind.JoinCondition && i.InsertText == "o2.OrderId = x.OrderId");
        }

        // #3 o formatador não troca a caixa de identificadores do usuário
        [Fact]
        public void Formatter_KeepsIdentifierCase()
        {
            var sql = "select p.Type, p.Owner, Level, Path from dbo.Produto p where p.First = 1";
            var r = new SqlFormatter().Format(sql);
            Assert.Contains("p.Type", r);
            Assert.Contains("p.Owner", r);
            Assert.Contains("Level", r);
            Assert.Contains("Path", r);
            Assert.Contains("p.First", r);
            Assert.StartsWith("SELECT", r);
            Assert.True(SqlFormatter.IsEquivalent(sql, r));
        }

        [Fact]
        public void IsEquivalent_RejectsIdentifierCaseChange()
        {
            Assert.False(SqlFormatter.IsEquivalent("SELECT p.Type FROM t p", "SELECT p.TYPE FROM t p"));
            Assert.False(SqlFormatter.IsEquivalent("SELECT Nome FROM t", "SELECT NOME FROM t"));
            Assert.True(SqlFormatter.IsEquivalent("select count(*) from t", "SELECT COUNT(*) FROM t"));
        }

        // Encontrado no SQL 2008 real: ")" logo depois de um comentário de linha caía dentro do comentário
        [Theory]
        [InlineData("INSERT INTO t (a, b)\nVALUES (0, --Terminal\n        0 --IdRef\n)")]
        [InlineData("SELECT a FROM t WHERE (x = 1 --OR y = 2\n)")]
        [InlineData("SELECT COUNT(* -- tudo\n) FROM t")]
        public void LineCommentBeforeCloseParen_StaysEquivalent(string sql)
        {
            var f = new SqlFormatter().Format(sql);
            Assert.True(SqlFormatter.IsEquivalent(sql, f), f);
        }

        // Compatibilidade por versão: SQL 2008 (compat 100) não recebe sugestões de versões novas
        private static InMemoryMetadataProvider Versioned(int? server, int? compat)
        {
            var p = TestData.Provider();
            var db = p.GetDatabase(null);
            db.ServerMajorVersion = server;
            db.CompatibilityLevel = compat;
            return p;
        }

        [Fact]
        public void Sql2008_HidesNewerFunctionsAndUsesCompatibleSnippets()
        {
            var md = Versioned(10, 100);
            var fns = Complete("SELECT |", md).Items.Where(i => i.Kind == SqlCompletionKind.Function).Select(i => i.DisplayText).ToList();
            Assert.Contains("ROW_NUMBER", fns);
            Assert.Contains("SYSDATETIME", fns);
            Assert.DoesNotContain("IIF", fns);
            Assert.DoesNotContain("STRING_AGG", fns);
            Assert.DoesNotContain("REGEXP_LIKE", fns);

            var tran = Complete("tran|", md).Items.Single(i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == "tran");
            Assert.DoesNotContain("THROW", tran.InsertText);
            Assert.Contains("RAISERROR", tran.InsertText);
            var crp = Complete("crp|", md).Items.Single(i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == "crp");
            Assert.StartsWith("CREATE PROCEDURE", crp.InsertText);

            var drop = Complete("dr|", md).Items.Single(i => i.DisplayText == "DROP TABLE IF EXISTS");
            Assert.Equal(SqlCompletionKind.Snippet, drop.Kind);
            Assert.StartsWith("IF OBJECT_ID(", drop.InsertText);
        }

        [Theory]
        [InlineData("SELECT II|", "IIF", "CASE WHEN ")]
        [InlineData("SELECT CONCA|", "CONCAT", "ISNULL(CAST(")]
        [InlineData("SELECT TRI|", "TRIM", "LTRIM(RTRIM(")]
        [InlineData("SELECT STRING_AG|", "STRING_AGG", "FOR XML PATH('')")]
        [InlineData("SELECT EOMONT|", "EOMONTH", "DATEADD(DAY, -1,")]
        [InlineData("SELECT GREATES|", "GREATEST", "SELECT MAX(v) FROM (VALUES")]
        [InlineData("THRO|", "THROW", "RAISERROR(")]
        [InlineData("dro|", "DROP TABLE IF EXISTS", "IF OBJECT_ID(N'")]
        public void Sql2008_OffersCompatibleEquivalent(string text, string name, string expectedStart)
        {
            var items = Complete(text, Versioned(10, 100)).Items;
            var eq = items.Single(i => i.DisplayText == name);
            Assert.Equal(SqlCompletionKind.Snippet, eq.Kind);
            Assert.Contains(expectedStart, eq.InsertText);
            Assert.Contains("2008", eq.Suffix);
            // nenhum item insere a função moderna "crua"
            Assert.DoesNotContain(items, i => i.Kind != SqlCompletionKind.Snippet && i.DisplayText == name);
        }

        // Variantes antigas de tran/btc também valem no SQL 2005 (DECLARE com valor inicial só existe a partir do 2008)
        [Theory]
        [InlineData(9)]
        [InlineData(10)]
        public void LegacySnippets_AvoidDeclareInitializer(int version)
        {
            foreach (var shortcut in new[] { "tran", "btc" })
            {
                var s = Complete(shortcut + "|", Versioned(version, version * 10)).Items
                    .Single(i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == shortcut);
                Assert.DoesNotContain("= ERROR_MESSAGE()", s.InsertText.Replace("SET @msg = ERROR_MESSAGE()", ""));
                Assert.Contains("SET @msg = ERROR_MESSAGE()", s.InsertText);
            }
        }

        [Fact]
        public void ModernServer_InsertsRealFunction()
        {
            var iif = Complete("SELECT II|", Versioned(16, 160)).Items.Single(i => i.DisplayText == "IIF");
            Assert.Equal(SqlCompletionKind.Function, iif.Kind);
        }

        [Fact]
        public void NoEquivalent_StaysHiddenOn2008()
        {
            var items = Complete("SELECT JSON_V|", Versioned(10, 100)).Items;
            Assert.DoesNotContain(items, i => i.DisplayText == "JSON_VALUE");
        }

        [Fact]
        public void CompatibilityLevel_LimitsNewServer()
        {
            // SQL 2025 com banco em compatibilidade 100: vale o menor
            var fns = Complete("SELECT |", Versioned(17, 100)).Items.Where(i => i.Kind == SqlCompletionKind.Function).Select(i => i.DisplayText).ToList();
            Assert.DoesNotContain("STRING_SPLIT", fns);
            var modern = Complete("SELECT |", Versioned(17, 170)).Items.Select(i => i.DisplayText).ToList();
            Assert.Contains("STRING_SPLIT", modern);
            Assert.Contains("REGEXP_LIKE", modern);
        }

        [Fact]
        public void UnknownVersion_SuggestsEverythingModern()
        {
            var crp = Complete("crp|").Items.Single(i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == "crp");
            Assert.StartsWith("CREATE OR ALTER", crp.InsertText);
        }

        // #4 linhas GO dentro de comentário de bloco não são separadores
        [Fact]
        public void GoInsideBlockComment_IsNotABatchSeparator()
        {
            var text = "/*\nSELECT 1\nGO\nselect x from \n*/";
            int caret = text.IndexOf("from ") + 5;
            Assert.False(CompletionEngine.ShouldTrigger(text, caret, ' '));
            Assert.Null(EditorFeatures.TryFixKeywordCase(text.Substring(0, caret - 1), caret - 1, KeywordCase.Upper, false));
            ScriptAnalyzer.GetBatchBounds(text, caret, out int s, out int e);
            Assert.Equal(0, s);
            Assert.Equal(text.Length, e);
            Assert.Equal(0, ScriptAnalyzer.FindBatchStart(text, caret));
        }

        [Fact]
        public void GoInsideString_IsNotABatchSeparator()
        {
            var text = "SELECT 'linha\nGO\nfim' AS x\nSELECT * FROM ";
            ScriptAnalyzer.GetBatchBounds(text, text.Length, out int s, out _);
            Assert.Equal(0, s);
        }

        // #5 nomes entre colchetes não ganham maiúsculas
        [Theory]
        [InlineData("SELECT * FROM [Sales Order")]
        [InlineData("SELECT * FROM [Order Details] o JOIN [Sales Order")]
        public void BracketedName_KeepsCase(string text)
        {
            Assert.Null(EditorFeatures.TryFixKeywordCase(text, text.Length, KeywordCase.Upper, false));
        }

        [Fact]
        public void KeywordAfterClosedBracket_StillUppercased()
        {
            var text = "SELECT * FROM [Order Details] where";
            Assert.Equal("WHERE", EditorFeatures.TryFixKeywordCase(text, text.Length, KeywordCase.Upper, false)?.Text);
        }

        // #8 UPDATE TOP ( sem fechar não puxa tabelas de fora da instrução
        [Fact]
        public void UnclosedUpdateTop_DoesNotScanFromBatchStart()
        {
            var text = "SELECT a FROM Customers c\nUPDATE TOP (";
            var a = ScriptAnalyzer.Analyze(text, text.Length);
            var update = a.Statements.Last();
            Assert.Equal("UPDATE", update.FirstKeyword);
            Assert.DoesNotContain(update.Tables, t => t.ObjectName == "Customers");
        }

        // #10 sinônimo para outro banco resolve no banco certo
        [Fact]
        public void Synonym_ToOtherDatabase_UsesThatDatabase()
        {
            var local = new DatabaseMetadata("Loja");
            local.Schemas.Add("dbo");
            local.AddObject(new DbObject(1, "dbo", "Products", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo> { new ColumnInfo("LocalCol", "int", false, 1) }
            });
            local.AddObject(new DbObject(2, "dbo", "Prod", DbObjectType.Synonym) { BaseObjectName = "[Estoque].[dbo].[Products]" });

            var remote = new DatabaseMetadata("Estoque");
            remote.Schemas.Add("dbo");
            remote.AddObject(new DbObject(10, "dbo", "Products", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo> { new ColumnInfo("Sku", "varchar(20)", false, 1) }
            });

            var r = Complete("SELECT p.| FROM dbo.Prod p", new InMemoryMetadataProvider(local, remote));
            var cols = r.Items.Where(i => i.Kind == SqlCompletionKind.Column && i.FilterText != "*").Select(i => i.DisplayText).ToList();
            Assert.Contains("Sku", cols);
            Assert.DoesNotContain("LocalCol", cols);
        }

        [Theory]
        [InlineData("SELECT", false)]
        [InlineData("ven", false)]
        [InlineData("@id", false)]
        [InlineData("#tmp", false)]
        [InlineData("[Order Det", false)]
        [InlineData("[Order Details]", false)]
        [InlineData("[a]]b", false)]
        [InlineData("FROM ", true)]
        [InlineData("SELECT * FROM venda", true)]
        [InlineData("a=", true)]
        [InlineData("[Order Details] x", true)]
        [InlineData("[abc\n", true)]
        public void Sessao_EncerraQuandoAPalavraTermina(string spanText, bool broken)
        {
            Assert.Equal(broken, IdentifierHelper.IsWordBroken(spanText));
        }

        [Fact]
        public void EspacoAposFrom_AbreListaDeTabelas()
        {
            Assert.True(CompletionEngine.ShouldTrigger("SELECT * FROM ", 14, ' '));
            var r = Complete("SELECT * FROM |");
            Assert.Contains(r.Items, i => i.Kind == SqlCompletionKind.Table);
            Assert.DoesNotContain(r.Items, i => i.Kind == SqlCompletionKind.Keyword && i.DisplayText == "DELETE FROM");
        }

        // teste de usabilidade no SSMS: "alias.*" aparecia em WHERE/ON, onde não é válido
        [Theory]
        [InlineData("SELECT * FROM Customers c WHERE c.|")]
        [InlineData("SELECT * FROM Orders o JOIN Customers c ON c.|")]
        [InlineData("SELECT * FROM Customers c ORDER BY c.|")]
        public void AliasDot_ForaDoSelect_NaoOfereceEstrela(string text)
        {
            var r = Complete(text);
            Assert.Contains(r.Items, i => i.DisplayText == "Name");
            Assert.DoesNotContain(r.Items, i => i.FilterText == "*");
        }

        [Fact]
        public void Snippet_DescricaoNaoRepeteOTexto()
        {
            var r = Complete("sst|");
            var sst = r.Items.Single(i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == "sst");
            Assert.Equal("Snippet: " + sst.Suffix, sst.Description);
        }

        // a expansão de * numa consulta de uma linha usava LF num documento CRLF e deixava o FROM colado
        [Fact]
        public void ExpandStar_UmaLinha_UsaQuebraDoEditorEPassaFromParaALinhaSeguinte()
        {
            var text = "SELECT * FROM Orders o JOIN Customers c ON c.Id = o.CustomerId";
            var edit = EditorFeatures.TryExpandStar(text, 8, TestData.Provider(), "\r\n");
            Assert.NotNull(edit);
            var result = text.Substring(0, edit.Start) + edit.Text + text.Substring(edit.Start + edit.Length);
            var semCrlf = result.Replace("\r\n", "");
            Assert.DoesNotContain("\n", semCrlf); // nenhum LF ou CR solto
            Assert.DoesNotContain("\r", semCrlf);
            Assert.Contains("c.Email\r\nFROM Orders o", result);
            Assert.StartsWith("SELECT o.OrderId,\r\n       o.CustomerId,", result);
        }

        // teste no SSMS: "getd(" virava "GETDATE()(" e "veic." virava "Veiculo v."
        [Theory]
        [InlineData("GETDATE()", SqlCompletionKind.Function, '(', "GETDATE")]
        [InlineData("dbo.fnItens($|$)", SqlCompletionKind.TableFunction, '(', "dbo.fnItens")]
        [InlineData("[Pedido(antigo)] p", SqlCompletionKind.Table, '(', "[Pedido(antigo)] p")]
        [InlineData("Customers c", SqlCompletionKind.Table, '.', "Customers")]
        [InlineData("[Order Details] od", SqlCompletionKind.Table, '.', "[Order Details]")]
        [InlineData("[Order Details]", SqlCompletionKind.Table, '.', "[Order Details]")]
        [InlineData("dbo", SqlCompletionKind.Schema, '.', "dbo")]
        [InlineData("Customers c", SqlCompletionKind.Table, ',', "Customers c")]
        public void ConfirmarComCaractere_AjustaOTextoInserido(string insert, SqlCompletionKind kind, char ch, string expected)
        {
            var item = new SqlCompletionItem("x", insert, kind, 0);
            Assert.Equal(expected, CompletionEngine.InsertTextForCommitChar(item, ch));
        }

        // Ctrl+Espaço com o cursor no meio da palavra: a lista vale para a palavra inteira
        [Theory]
        [InlineData("SELECT * F|R")]
        [InlineData("SELECT * FR|")]
        [InlineData("SELECT * |FR")]
        public void CursorNaPalavra_SubstituiAPalavraInteira(string text)
        {
            var r = Complete(text);
            Assert.Equal(9, r.ReplaceStart);
            Assert.Equal(2, r.ReplaceLength);
            Assert.Contains(r.Items, i => i.Kind == SqlCompletionKind.Keyword && i.DisplayText == "FROM");
        }

        // teste no SSMS: Enter não confirmava "FROM" em "SELECT * fr" (seleção suave, como se fosse um alias)
        [Theory]
        [InlineData("SELECT * fr|", false)]
        [InlineData("SELECT c.* fr|", false)]
        [InlineData("SELECT TOP 10 * fr|", false)]
        [InlineData("SELECT TOP (10) * fr|", false)]
        [InlineData("SELECT Id, * fr|", false)]
        [InlineData("SELECT Id fr|", true)]        // aqui pode ser um alias novo
        [InlineData("SELECT Total * fr|", false)]  // multiplicação: "fr" é operando, não alias
        public void DepoisDaEstrela_SelecaoNormal(string text, bool suggestion)
        {
            Assert.Equal(suggestion, Complete(text).SuggestionMode);
        }

        [Fact]
        public void ExpandStar_DocumentoLf_ContinuaLf()
        {
            var text = "-- x\nSELECT * FROM Orders o JOIN Customers c ON c.Id = o.CustomerId";
            var edit = EditorFeatures.TryExpandStar(text, 13, TestData.Provider(), "\r\n");
            Assert.NotNull(edit);
            Assert.DoesNotContain("\r", edit.Text);
            Assert.EndsWith("c.Email\n", edit.Text);
        }
    }
}
