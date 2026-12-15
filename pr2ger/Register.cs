using pr2ger.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Data;
using System.Data.Entity;
using System.Globalization;

namespace pr2ger
{
    internal class Choice
    {
        public int Id, Parent;
        public string Name, Tag;
        public override string ToString() { return Name; }
    }

    internal class Register
    {
        public PageDef Page;
        public readonly DataTable Table = new DataTable();
        public readonly Dictionary<Type,Dictionary<int,Choice>> Lists=new Dictionary<Type,Dictionary<int,Choice>>();
        public readonly Dictionary<DataRow,object> Items=new Dictionary<DataRow,object>();
        public readonly Dictionary<int,decimal> Pending=new Dictionary<int,decimal>();

        static IEnumerable<Choice> Lookup(ProductionLogisticsEntities db,Type t)
        {
            if(t==typeof(Product)) return db.Product.Select(x=>new Choice{Id=x.ProductID,Name=x.Article+" · "+x.ProductName});
            if(t==typeof(Material)) return db.Material.Select(x=>new Choice{Id=x.MaterialID,Name=x.MaterialName+" ("+x.Code+", "+x.UnitOfMeasure.Symbol+")"});
            if(t==typeof(UnitOfMeasure)) return db.UnitOfMeasure.Select(x=>new Choice{Id=x.UnitID,Name=x.Symbol});
            if(t==typeof(Category)) return db.Category.Select(x=>new Choice{Id=x.CategoryID,Name=x.CategoryName});
            if(t==typeof(TechRoute)) return db.TechRoute.Include(x=>x.Product).ToList().Select(x=>new Choice{Id=x.RouteID,Name=x.Product.ProductName+" · "+x.RouteName+" v"+x.VersionNo});
            if(t==typeof(TechOperation)) return db.TechOperation.ToList().Select(x=>new Choice{Id=x.OperationID,Name=x.StepNo+". "+x.OperationName,Parent=x.RouteID});
            if(t==typeof(Customer)) return db.Customer.Select(x=>new Choice{Id=x.CustomerID,Name=x.CustomerName});
            if(t==typeof(Supplier)) return db.Supplier.Select(x=>new Choice{Id=x.SupplierID,Name=x.SupplierName});
            if(t==typeof(Employee)) return db.Employee.Select(x=>new Choice{Id=x.EmployeeID,Name=x.FullName+" · "+x.PersonnelNo});
            if(t==typeof(Department)) return db.Department.Select(x=>new Choice{Id=x.DepartmentID,Name=x.DepartmentName});
            if(t==typeof(Qualification)) return db.Qualification.Select(x=>new Choice{Id=x.QualificationID,Name=x.QualificationName});
            if(t==typeof(Role)) return db.Role.Select(x=>new Choice{Id=x.RoleID,Name=x.RoleName});
            if(t==typeof(Equipment)) return db.Equipment.Select(x=>new Choice{Id=x.EquipmentID,Name=x.Model+" · "+x.InventoryNo,Tag=x.Status});
            if(t==typeof(Warehouse)) return db.Warehouse.Select(x=>new Choice{Id=x.WarehouseID,Name=x.WarehouseName,Tag=x.WarehouseType});
            if(t==typeof(PurchaseOrder)) return db.PurchaseOrder.Select(x=>new Choice{Id=x.PurchaseOrderID,Name=x.OrderNo+" · "+x.Supplier.SupplierName});
            if(t==typeof(PurchaseOrderLine)) return db.PurchaseOrderLine.Select(x=>new Choice{Id=x.LineID,Name=x.PurchaseOrder.OrderNo+" · "+x.Material.MaterialName+" ("+x.Material.UnitOfMeasure.Symbol+")"});
            if(t==typeof(ProductionOrder)) return db.ProductionOrder.Select(x=>new Choice{Id=x.ProductionOrderID,Name=x.OrderNo+" · "+x.TechRoute.Product.ProductName,Parent=x.RouteID});
            if(t==typeof(ProductionStage)) return db.ProductionStage.Include(x=>x.ProductionOrder).Include(x=>x.TechOperation).ToList()
                .Select(x=>new Choice{Id=x.StageID,Name=x.ProductionOrder.OrderNo+" · "+x.TechOperation.OperationName+" / "+x.AttemptNo});
            throw new InvalidOperationException("Не найден справочник "+t.Name);
        }
        public string Format(Field f,object item)
        {
            object v=f.Read(item);
            if(v==null) return "";
            if(f.Multiple) return string.Join(", ", Store.Ids(f,item).Select(id=>Lists[f.Link][id].Name));
            if(f.Link!=null) return Lists[f.Link][(int)v].Name;
            if(v is bool) return f.Options[(bool)v?0:1];
            if(v is DateTime) return ((DateTime)v).ToString(f.WithTime?"dd.MM.yyyy HH:mm:ss":"dd.MM.yyyy");
            if(v is decimal) return ((decimal)v).ToString("0.###");
            return v.ToString();
        }

        public Register(User actor, PageDef page)
        {
            Page=page;
            using(var db=Store.Open())
            using(var tx=db.Database.BeginTransaction(IsolationLevel.RepeatableRead))
            {
                Store.Verify(db,actor);
                Store.Require(page.CanRead(Store.Rights(actor)),"Доступ закрыт.");
                var query=db.Set(page.Type).AsNoTracking();
                foreach(var f in page.Fields)
                {
                    if(f.Multiple) query=query.Include(f.Name);
                    if(f.Link!=null && !Lists.ContainsKey(f.Link))
                        Lists.Add(f.Link,Lookup(db,f.Link).ToDictionary(x=>x.Id));
                    var column=Table.Columns.Add(f.Name, f.Kind==typeof(DateTime) || f.Kind==typeof(decimal) ||
                        f.Kind==typeof(int) && f.Link==null ? f.Kind : typeof(string));
                    column.Caption=f.Caption;
                }
                var data=new List<object>();
                foreach(object item in query) data.Add(item);
                var t=page.Type;
                var purchases=new List<PurchaseOrderLine>();
                if(t==typeof(PurchaseOrderLine)||t==typeof(PurchaseReceipt))
                {
                    foreach(var l in db.PurchaseOrderLine.Select(l=>new {l.LineID, Left=l.OrderedQty-(l.PurchaseReceipt.Sum(r=>(decimal?)(r.GoodQty+r.DefectQty))??0)}))
                        Pending[l.LineID]=l.Left;
                }
                if(t==typeof(PurchaseOrder))
                {
                    Table.Columns.Add("Delivery").Caption="Состояние";
                    Table.Columns.Add("Total",typeof(decimal)).Caption="Сумма, ₽";
                    foreach(var line in db.PurchaseOrderLine.Include(x=>x.PurchaseReceipt))
                        purchases.Add(line);
                }
                if(t==typeof(PurchaseOrderLine))
                {
                    Table.Columns.Add("Pending",typeof(decimal)).Caption="Ожидается";
                    Table.Columns.Add("Cost",typeof(decimal)).Caption="Сумма, ₽";
                }
                if(t==typeof(StockBalance)) Table.Columns.Add("State").Caption="Состояние";
                var limits=t==typeof(StockBalance)?db.Material.ToDictionary(x=>x.MaterialID,x=>x.MinimumStock):null;
                if(t==typeof(WorkLog)||t==typeof(EquipmentUsageLog)) Table.Columns.Add("Minutes",typeof(double)).Caption="Минут";
                foreach(var item in data.OrderByDescending(x=>(int)page.Key(x)[0]))
                {
                    var r=Table.NewRow();
                    foreach(var f in page.Fields)
                        r[f.Name]=Table.Columns[f.Name].DataType==typeof(string)?Format(f,item):f.Read(item)??DBNull.Value;
                    var order=item as PurchaseOrder;
                    if(order!=null)
                    {
                        var details=purchases.Where(x=>x.PurchaseOrderID==order.PurchaseOrderID).ToList();
                        r["Total"]=details.Sum(x=>Math.Round(x.OrderedQty*x.UnitPrice,2));
                        r["Delivery"]=details.Count==0?"Нет позиций":
                            details.All(x=>x.OrderedQty==x.PurchaseReceipt.Sum(y=>y.GoodQty+y.DefectQty))?"Получен":
                            details.Any(x=>x.PurchaseReceipt.Count>0)?"Частично получен":"Ожидается";
                    }
                    var line=item as PurchaseOrderLine;
                    if(line!=null) {r["Pending"]=Pending[line.LineID]; r["Cost"]=Math.Round(line.UnitPrice*line.OrderedQty,2);}
                    var balance=item as StockBalance;
                    if(balance!=null) r["State"]=Lists[typeof(Warehouse)][balance.WarehouseID].Tag=="Брак"?"Брак":
                        balance.Quantity<limits[balance.MaterialID]?"Ниже минимума":"В норме";
                    if(Table.Columns.Contains("Minutes")) r["Minutes"]=Math.Round(((DateTime)r["FinishedAt"]-(DateTime)r["StartedAt"]).TotalMinutes,1);
                    Table.Rows.Add(r);
                    Items[r]=item;
                }
                tx.Commit();
            }
        }
    }
}
