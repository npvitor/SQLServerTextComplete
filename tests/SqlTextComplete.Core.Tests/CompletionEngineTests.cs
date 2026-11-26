using System.Linq;
using SqlTextComplete.Core.Completion;
using Xunit;

namespace SqlTextComplete.Core.Tests
{
    public class CompletionEngineTests
    {
        private static CompletionResult Complete(string textWithCaret, CompletionOptions options = null)
        {
            int caret = textWithCaret.IndexOf('|');
            var text = textWithCaret.Remove(caret, 1);
            return new CompletionEngine(options).GetCompletions(text, caret, TestData.Provider());
        }

        private static string[] Displays(CompletionResult r, SqlCompletionKind kind) =>
            r.Items.Where(i => i.Kind == kind && i.FilterText != "*").Select(i => i.DisplayText).ToArray();

        [Fact]
        public void From_SuggestsTablesWithAutoAlias()
        {
            var r = Complete("SELECT * FROM Cu|");
            Assert.Equal(CompletionContextKind.TableSource, r.Context);
            var item = r.Items.Single(i => i.DisplayText == "Customers");
            Assert.Equal("Customers c", item.InsertText);
            Assert.Contains("OrderItems", Displays(r, SqlCompletionKind.Table));
            Assert.Equal("sales.OrderItems oi", r.Items.Single(i => i.DisplayText == "OrderItems").InsertText);
            Assert.Equal(14, r.ReplaceStart);
        }

        [Fact]
        public void AutoAlias_AvoidsExistingAliases()
        {
            var r = Complete("SELECT * FROM Customers c JOIN Cu|");
            Assert.Equal("Customers c1", r.Items.Single(i => i.DisplayText == "Customers").InsertText);
        }

        [Fact]
        public void AliasDot_SuggestsColumnsAndStar()
        {
            var r = Complete("SELECT c.| FROM Customers c");
            Assert.Equal(CompletionContextKind.QualifiedMember, r.Context);
            Assert.Equal(new[] { "* (todas as colunas)", "Id", "Name", "Email" }, r.Items.Select(i => i.DisplayText).ToArray());
            Assert.Equal("Id, c.Name, c.Email", r.Items[0].InsertText);
        }

        [Fact]
        public void SelectList_SuggestsColumnsFromTablesAfterCaret()
        {
            var r = Complete("SELECT Na| FROM Customers c JOIN Orders o ON o.CustomerId = c.Id");
            Assert.Equal(CompletionContextKind.Expression, r.Context);
            var cols = Displays(r, SqlCompletionKind.Column);
            Assert.Contains("Name", cols);
            Assert.Contains("Total", cols);
            // coluna ambígua é qualificada
            Assert.Contains(r.Items, i => i.DisplayText == "Id" && i.InsertText == "Id");
            Assert.Contains(r.Items, i => i.DisplayText == "OrderId" && i.InsertText == "OrderId");
        }

        [Fact]
        public void AmbiguousColumns_AreQualified()
        {
            var r = Complete("SELECT | FROM Orders o JOIN sales.OrderItems i ON i.OrderId = o.OrderId");
            var orderIds = r.Items.Where(i => i.DisplayText == "OrderId").Select(i => i.InsertText).ToList();
            Assert.Contains("o.OrderId", orderIds);
            Assert.Contains("i.OrderId", orderIds);
        }

        [Fact]
        public void JoinOn_SuggestsForeignKeyCondition()
        {
            var r = Complete("SELECT * FROM Customers c JOIN Orders o ON |");
            var join = r.Items.First(i => i.Kind == SqlCompletionKind.JoinCondition);
            Assert.Equal("o.CustomerId = c.Id", join.InsertText);
        }

        [Fact]
        public void Exec_SuggestsProceduresAndParameters()
        {
            var r = Complete("EXEC usp|");
            Assert.Equal(CompletionContextKind.Procedure, r.Context);
            Assert.Contains("uspGetOrders", Displays(r, SqlCompletionKind.Procedure));

            var p = Complete("EXEC dbo.uspGetOrders @CustomerId = 1, @|");
            var pars = Displays(p, SqlCompletionKind.Parameter);
            Assert.Equal(new[] { "@From" }, pars);
        }

        [Fact]
        public void SchemaDot_SuggestsObjectsOfSchema()
        {
            var r = Complete("SELECT * FROM sales.|");
            Assert.Equal(new[] { "OrderItems" }, r.Items.Select(i => i.DisplayText).ToArray());
        }

        [Fact]
        public void DatabaseDot_SuggestsSchemas_AndThreePartColumns()
        {
            var r = Complete("SELECT * FROM Estoque.|");
            Assert.Contains("dbo", Displays(r, SqlCompletionKind.Schema));
            var c = Complete("SELECT p.| FROM Estoque.dbo.Products p");
            Assert.Contains("Sku", Displays(c, SqlCompletionKind.Column));
        }

        [Fact]
        public void InsertColumnList_SuggestsColumnsOfTarget()
        {
            var r = Complete("INSERT INTO Customers (|");
            Assert.Equal(CompletionContextKind.InsertColumns, r.Context);
            Assert.Equal("Name, Email", r.Items.First().InsertText); // sem identity
            Assert.Contains("Email", Displays(r, SqlCompletionKind.Column));
        }

        [Fact]
        public void UpdateSet_SuggestsColumnsOfTarget()
        {
            var r = Complete("UPDATE Customers SET Em|");
            Assert.Contains("Email", Displays(r, SqlCompletionKind.Column));
        }

        [Fact]
        public void Variables_AreSuggestedWhenTypingAt()
        {
            var r = Complete("DECLARE @Total int = 1;\nSELECT @|");
            Assert.Contains("@Total", Displays(r, SqlCompletionKind.Variable));
            Assert.DoesNotContain(r.Items, i => i.Kind == SqlCompletionKind.Keyword);
        }

        [Fact]
        public void TempTableColumns_AreKnown()
        {
            var r = Complete("CREATE TABLE #tmp (Id int, Nome varchar(10));\nSELECT t.| FROM #tmp t");
            Assert.Contains("Nome", Displays(r, SqlCompletionKind.Column));
        }

        [Fact]
        public void CteColumns_AreKnown()
        {
            var r = Complete("WITH x AS (SELECT Id, Name AS Nome FROM Customers) SELECT x.| FROM x");
            Assert.Equal(new[] { "Id", "Nome" }, Displays(r, SqlCompletionKind.Column));
        }

        [Fact]
        public void DerivedTableColumns_AreKnown()
        {
            var r = Complete("SELECT d.| FROM (SELECT Total, COUNT(*) AS Qtd FROM Orders GROUP BY Total) d");
            Assert.Equal(new[] { "Total", "Qtd" }, Displays(r, SqlCompletionKind.Column));
        }

        [Fact]
        public void AfterTableName_IsSuggestionModeForAlias()
        {
            var r = Complete("SELECT * FROM Customers c|");
            Assert.Equal(CompletionContextKind.AfterTableSource, r.Context);
            Assert.True(r.SuggestionMode);
        }

        [Fact]
        public void InsideCommentOrString_ReturnsNothing()
        {
            Assert.Empty(Complete("SELECT 'abc|' FROM Customers").Items);
            Assert.Empty(Complete("-- SELECT |").Items);
            Assert.Empty(Complete("/* SELECT | */").Items);
        }

        [Fact]
        public void DataType_AfterDeclareVariable()
        {
            var r = Complete("DECLARE @x nv|");
            Assert.Equal(CompletionContextKind.DataType, r.Context);
            Assert.Contains("NVARCHAR", Displays(r, SqlCompletionKind.DataType));
        }

        [Fact]
        public void Use_SuggestsDatabases()
        {
            var r = Complete("USE |");
            Assert.Equal(new[] { "Loja", "Estoque" }, Displays(r, SqlCompletionKind.Database));
        }

        [Fact]
        public void KeywordCase_LowerOption()
        {
            var r = Complete("sel|", new CompletionOptions { KeywordCase = KeywordCase.Lower });
            Assert.Contains("select", Displays(r, SqlCompletionKind.Keyword));
        }

        [Fact]
        public void Snippets_AreOfferedAtStatementStart()
        {
            var r = Complete("ssf|");
            Assert.Contains(r.Items, i => i.Kind == SqlCompletionKind.Snippet && i.DisplayText == "ssf");
        }

        [Fact]
        public void BracketPrefix_InsertsBracketedName()
        {
            var r = Complete("SELECT * FROM dbo.[Cu|");
            Assert.Equal("[Customers]", r.Items.Single(i => i.DisplayText == "Customers").InsertText.Split(' ')[0]);
        }

        [Fact]
        public void SeparateBatches_DoNotLeakAliases()
        {
            var r = Complete("SELECT * FROM Customers c\nGO\nSELECT c.| FROM Orders o");
            Assert.Empty(r.Items);
        }

        [Fact]
        public void ScalarFunctions_AreSchemaQualified()
        {
            var r = Complete("SELECT fn| FROM Orders");
            Assert.Equal("dbo.fnTax", r.Items.Single(i => i.DisplayText == "fnTax").InsertText);
        }

        [Fact]
        public void NoArgFunctions_GetParentheses()
        {
            var r = Complete("SELECT GETD|");
            Assert.Equal("GETDATE()", r.Items.Single(i => i.DisplayText == "GETDATE").InsertText);
        }

        [Theory]
        [InlineData("S", 1, 'S', true)]
        [InlineData("SE", 2, 'E', false)]
        [InlineData("SELECT * FROM ", 14, ' ', true)]
        [InlineData("SELECT a ", 9, ' ', false)]
        [InlineData("SELECT c.", 9, '.', true)]
        [InlineData("SELECT 1.", 9, '.', false)]
        [InlineData("-- x", 4, 'x', false)]
        public void ShouldTrigger(string text, int caret, char ch, bool expected)
        {
            Assert.Equal(expected, CompletionEngine.ShouldTrigger(text, caret, ch));
        }

        [Fact]
        public void CommitOnDot_OnlyForObjectLikeItems()
        {
            var table = new SqlCompletionItem("Customers", "Customers", SqlCompletionKind.Table, 1);
            var kw = new SqlCompletionItem("TABLE", "TABLE", SqlCompletionKind.Keyword, 1);
            Assert.True(CompletionEngine.ShouldCommitOnChar(table, "Cus", '.'));
            Assert.False(CompletionEngine.ShouldCommitOnChar(kw, "t", '.'));
            Assert.False(CompletionEngine.ShouldCommitOnChar(table, "", '.'));
        }
    }
}
