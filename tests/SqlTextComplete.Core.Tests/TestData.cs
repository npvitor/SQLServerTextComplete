using System.Collections.Generic;
using SqlTextComplete.Core.Metadata;

namespace SqlTextComplete.Core.Tests
{
    internal static class TestData
    {
        public static InMemoryMetadataProvider Provider()
        {
            var db = new DatabaseMetadata("Loja");
            db.Schemas.AddRange(new[] { "dbo", "sales", "sys" });

            var customers = new DbObject(1, "dbo", "Customers", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo>
                {
                    new ColumnInfo("Id", "int", false, 1, isIdentity: true, isPrimaryKey: true),
                    new ColumnInfo("Name", "nvarchar(100)", false, 2),
                    new ColumnInfo("Email", "varchar(200)", true, 3),
                }
            };
            var orders = new DbObject(2, "dbo", "Orders", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo>
                {
                    new ColumnInfo("OrderId", "int", false, 1, isIdentity: true, isPrimaryKey: true),
                    new ColumnInfo("CustomerId", "int", false, 2),
                    new ColumnInfo("Total", "decimal(18,2)", false, 3),
                    new ColumnInfo("CreatedAt", "datetime2", false, 4),
                }
            };
            var orderItems = new DbObject(3, "sales", "OrderItems", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo>
                {
                    new ColumnInfo("OrderId", "int", false, 1),
                    new ColumnInfo("Product", "nvarchar(50)", false, 2),
                }
            };
            var view = new DbObject(4, "dbo", "vwBigOrders", DbObjectType.View)
            {
                Columns = new List<ColumnInfo> { new ColumnInfo("OrderId", "int", false, 1) }
            };
            var proc = new DbObject(5, "dbo", "uspGetOrders", DbObjectType.Procedure);
            proc.Parameters.Add(new ParameterInfo("@CustomerId", "int", false, false, 1));
            proc.Parameters.Add(new ParameterInfo("@From", "date", false, true, 2));
            var fn = new DbObject(6, "dbo", "fnTax", DbObjectType.ScalarFunction);
            var sysProc = new DbObject(7, "sys", "sp_help", DbObjectType.Procedure, isSystem: true);

            foreach (var o in new[] { customers, orders, orderItems, view, proc, fn, sysProc })
                db.AddObject(o);

            var fk = new ForeignKeyInfo("FK_Orders_Customers", parentObjectId: 2, referencedObjectId: 1);
            fk.ColumnPairs.Add(new KeyValuePair<string, string>("CustomerId", "Id"));
            db.ForeignKeys.Add(fk);

            var other = new DatabaseMetadata("Estoque");
            other.Schemas.Add("dbo");
            other.AddObject(new DbObject(10, "dbo", "Products", DbObjectType.Table)
            {
                Columns = new List<ColumnInfo> { new ColumnInfo("Sku", "varchar(20)", false, 1) }
            });

            return new InMemoryMetadataProvider(db, other);
        }
    }
}
