using System.Collections.Generic;
using SqlTextComplete.Core.Completion;
using SqlTextComplete.Core.Formatting;
using SqlTextComplete.Core.Parsing;
using Xunit;

namespace SqlTextComplete.Core.Tests
{
    public class MatcherTests
    {
        [Theory]
        [InlineData("Customers", "customers", MatchKind.Exact)]
        [InlineData("Customers", "cus", MatchKind.Prefix)]
        [InlineData("CustomerId", "cid", MatchKind.WordStart)]
        [InlineData("Order_Details", "ode", MatchKind.WordStart)]
        [InlineData("SalesOrderHeader", "soh", MatchKind.WordStart)]
        [InlineData("Customers", "tom", MatchKind.Contains)]
        [InlineData("Customers", "xyz", MatchKind.None)]
        [InlineData("@Total", "tot", MatchKind.Prefix)]
        [InlineData("Total", "@to", MatchKind.None)]
        [InlineData("Customers", "[cus", MatchKind.Prefix)]
        public void Match(string candidate, string pattern, MatchKind expected)
        {
            Assert.Equal(expected, Matcher.Match(candidate, pattern));
        }

        [Fact]
        public void Highlights_WordStart()
        {
            var spans = new List<MatchSpan>();
            Matcher.Match("CustomerId", "cid", spans);
            Assert.Equal(2, spans.Count);
            Assert.Equal(0, spans[0].Start);
            Assert.Equal(8, spans[1].Start);
        }
    }

    public class IdentifierTests
    {
        [Theory]
        [InlineData("Customers", "Customers")]
        [InlineData("Order Details", "[Order Details]")]
        [InlineData("Key", "[Key]")]
        [InlineData("1abc", "[1abc]")]
        [InlineData("a]b", "[a]]b]")]
        public void Quote(string name, string expected) => Assert.Equal(expected, IdentifierHelper.Quote(name));

        [Theory]
        [InlineData("Customers", "c")]
        [InlineData("SalesOrderHeader", "soh")]
        [InlineData("order_items", "oi")]
        [InlineData("Ordens", "o")]
        public void Alias(string name, string expected) =>
            Assert.Equal(expected, IdentifierHelper.GenerateAlias(name, new List<string>()));

        [Fact]
        public void Alias_SkipsReservedWords()
        {
            // "IndexStats" -> "is" (reservada) -> "in" (reservada) -> "ind"
            Assert.Equal("ind", IdentifierHelper.GenerateAlias("IndexStats", new List<string>()));
        }

        [Fact]
        public void Qualifier_ReadsBracketsAndDoubleDot()
        {
            var text = "[My Db]..Tab.";
            var q = IdentifierHelper.ReadQualifierBackward(text, text.Length - 1, out int start);
            Assert.Equal(new[] { "My Db", "", "Tab" }, q);
            Assert.Equal(0, start);
        }
    }

    public class AnalyzerTests
    {
        [Fact]
        public void BatchBounds_SplitOnGo()
        {
            var text = "SELECT 1\nGO\nSELECT 2\ngo 5\nSELECT 3";
            ScriptAnalyzer.GetBatchBounds(text, text.IndexOf("2"), out int s, out int e);
            Assert.Equal("SELECT 2\n", text.Substring(s, e - s));
            Assert.Equal(text.IndexOf("SELECT 2"), ScriptAnalyzer.FindBatchStart(text, text.IndexOf("2")));
        }

        [Fact]
        public void Statements_SplitWithoutSemicolons()
        {
            var a = ScriptAnalyzer.Analyze("SELECT a FROM T1 x\nUPDATE T2 SET b = 1\nINSERT INTO T3 SELECT * FROM T4 UNION ALL SELECT * FROM T5", 0);
            Assert.Equal(3, a.Statements.Count);
            Assert.Equal("INSERT", a.Statements[2].FirstKeyword);
            Assert.Equal(3, a.Statements[2].Tables.Count);
        }

        [Fact]
        public void UseStatement_ChangesDatabase()
        {
            Assert.Equal("Estoque", ScriptAnalyzer.FindUseDatabase("USE Loja\nGO\nUSE [Estoque]\nSELECT ", 34));
        }
    }

    public class EditorFeatureTests
    {
        [Fact]
        public void ExpandStar_SingleTable()
        {
            var text = "SELECT * FROM Customers";
            var edit = EditorFeatures.TryExpandStar(text, 8, TestData.Provider());
            Assert.NotNull(edit);
            Assert.Equal(7, edit.Start);
            Assert.Equal("Id, Name, Email", edit.Text);
        }

        [Fact]
        public void ExpandStar_AliasStar()
        {
            var text = "SELECT o.* FROM Orders o JOIN Customers c ON c.Id = o.CustomerId";
            var edit = EditorFeatures.TryExpandStar(text, 10, TestData.Provider());
            Assert.Equal(7, edit.Start);
            Assert.Equal(3, edit.Length);
            Assert.StartsWith("o.OrderId,", edit.Text);
            Assert.Equal("o.OrderId, o.CustomerId, o.Total, o.CreatedAt", edit.Text); // até 4 colunas: na mesma linha
        }

        [Fact]
        public void ExpandStar_IgnoresMultiplication()
        {
            Assert.Null(EditorFeatures.TryExpandStar("SELECT Total * FROM Orders", 14, TestData.Provider()));
        }

        [Theory]
        [InlineData("select", 6, false, "SELECT")]
        [InlineData("SELECT", 6, false, null)]
        [InlineData("x = getdate", 11, true, "GETDATE")]
        [InlineData("x = getdate", 11, false, null)]
        [InlineData("c.key", 5, false, null)]
        [InlineData("-- select", 9, false, null)]
        [InlineData("SELECT name", 11, false, null)]
        public void KeywordCaseOnTyping(string text, int end, bool paren, string expected)
        {
            var edit = EditorFeatures.TryFixKeywordCase(text, end, KeywordCase.Upper, paren);
            Assert.Equal(expected, edit?.Text);
        }
    }

    public class FormatterTests
    {
        private static string F(string sql) => new SqlFormatter().Format(sql).Replace("\r\n", "\n");

        [Fact]
        public void BasicSelect()
        {
            var r = F("select a, b from t1 x inner join t2 y on x.id = y.id and x.k = 1 where a > 1 or b like 'x%' order by a");
            Assert.Equal(
                "SELECT\n    a,\n    b\nFROM t1 x\nINNER JOIN t2 y ON x.id = y.id\n    AND x.k = 1\nWHERE a > 1\n    OR b LIKE 'x%'\nORDER BY a",
                r);
        }

        [Fact]
        public void Subquery_IsIndented()
        {
            var r = F("select * from (select id from t where x in (1,2)) d");
            Assert.Equal("SELECT\n    *\nFROM (\n    SELECT\n        id\n    FROM t\n    WHERE x IN (1, 2)\n) d", r);
        }

        [Fact]
        public void PreservesStringsAndComments()
        {
            var r = F("select 'from  where' as x -- comentário select\nfrom t");
            Assert.Contains("'from  where'", r);
            Assert.Contains("-- comentário select\n", r);
            Assert.EndsWith("FROM t", r);
        }

        [Fact]
        public void BeginEnd_AndGo()
        {
            var r = F("if 1=1 begin select 1; update t set a=1, b=2 where c=3 end\ngo\nselect getdate()");
            Assert.Equal(
                "IF 1 = 1\nBEGIN\n    SELECT\n        1;\n    UPDATE t\n    SET a = 1,\n        b = 2\n    WHERE c = 3\nEND\n\nGO\nSELECT\n    GETDATE()",
                r);
        }

        [Fact]
        public void CaseExpression_StaysInline()
        {
            var r = F("select case when a = 1 then 'x' else 'y' end as c from t");
            Assert.Contains("CASE WHEN a = 1 THEN 'x' ELSE 'y' END AS c", r);
        }

        [Fact]
        public void BetweenAnd_NotBroken()
        {
            var r = F("select a from t where d between 1 and 2 and e = 3");
            Assert.Contains("WHERE d BETWEEN 1 AND 2\n    AND e = 3", r);
        }

        [Fact]
        public void CreateTable_ColumnsOnLines()
        {
            var r = F("create table dbo.T (Id int not null, Nome varchar(10) null)");
            Assert.Equal("CREATE TABLE dbo.T (\n    Id int NOT NULL,\n    Nome varchar(10) NULL\n)", r);
        }

        [Fact]
        public void Formatting_IsIdempotent()
        {
            var once = F("select a,b from t where x=1 and y=2 order by a");
            Assert.Equal(once, F(once));
        }

        [Theory]
        [InlineData("select a,b from t where x=1 and y=2 order by a")]
        [InlineData("SELECT N'it''s', [Order Details].[Unit Price] FROM [Order Details] -- c\n/* bloco */ WHERE 1=1")]
        [InlineData("WITH c AS (SELECT 1 AS x) SELECT * FROM c; UPDATE t SET a = (SELECT MAX(b) FROM u) WHERE id IN (1, 2)")]
        [InlineData("CREATE OR ALTER PROCEDURE dbo.p @a int AS BEGIN SET NOCOUNT ON; SELECT @a; END\nGO\nEXEC dbo.p 1")]
        [InlineData("select case when a between 1 and 2 then 'x' end from t left outer join u on t.id=u.id cross apply f(t.id) z")]
        public void Formatting_PreservesAllTokens(string sql)
        {
            var formatted = new SqlFormatter().Format(sql);
            Assert.True(SqlFormatter.IsEquivalent(sql, formatted), formatted);
        }

        [Fact]
        public void IsEquivalent_DetectsChanges()
        {
            Assert.False(SqlFormatter.IsEquivalent("SELECT 'a'", "SELECT 'A'"));
            Assert.False(SqlFormatter.IsEquivalent("SELECT a FROM t", "SELECT a FROM t2"));
            Assert.True(SqlFormatter.IsEquivalent("select a\nfrom t", "SELECT a FROM t"));
        }

        [Fact]
        public void UnaryMinus_AndScope()
        {
            var r = F("select -1, a-b, x.* from t x");
            Assert.Contains("-1,", r);
            Assert.Contains("a - b,", r);
            Assert.Contains("x.*", r);
        }
    }
}
