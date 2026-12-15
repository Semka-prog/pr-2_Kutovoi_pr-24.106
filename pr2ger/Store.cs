using pr2ger.Model;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity;
using System.Linq;
using System.Security.Cryptography;

namespace pr2ger
{
    internal static class Store
    {
        public static ProductionLogisticsEntities Open()
        {
            var db = new ProductionLogisticsEntities();
            db.Configuration.ProxyCreationEnabled = false;
            db.Configuration.LazyLoadingEnabled = false;
            return db;
        }

        public static void Require(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
        static string Hash(string password, byte[] salt)
        {
            using (var k = new Rfc2898DeriveBytes(password, salt, 200000, HashAlgorithmName.SHA256))
                return "pbkdf2-sha256$200000$"+Convert.ToBase64String(salt)+"$"+Convert.ToBase64String(k.GetBytes(32));
        }
        static string NewHash(string password)
        {
            Require(password.Trim().Length >= 8, "Пароль должен содержать не менее 8 символов.");
            byte[] salt = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(salt);
            return Hash(password, salt);
        }
        static bool Check(string password,string stored)
        {
            var parts = (stored??"").Split('$');
            if (parts.Length != 4) return false;
            string actual = Hash(password, Convert.FromBase64String(parts[2]));
            int diff = actual.Length ^ stored.Length;
            for (int i=0;i<Math.Min(actual.Length,stored.Length);i++) diff |= actual[i]^stored[i];
            return diff==0;
        }
        static bool Initial(ProductionLogisticsEntities db)
        {
            return !db.User.Any(u=>u.PasswordHash!=null || u.IsEnabled)
                && db.User.Any(u=>u.LoginName=="serov" && u.Employee.IsEmployed && u.Role.Any(r=>r.RoleName=="Администратор"))
                && db.Database.SqlQuery<int>("SELECT COALESCE(IS_MEMBER('db_owner'),0)").Single()==1;
        }
        public static bool FirstRun() { using(var db=Open()) return Initial(db); }

        public static User Login(string login,string password,bool setup)
        {
            using (var db=Open())
            using (var tx=db.Database.BeginTransaction(IsolationLevel.Serializable))
            {
                var u=db.User.Include(x=>x.Role).Include(x=>x.Employee).SingleOrDefault(x=>x.LoginName==login);
                if (setup)
                {
                    Require(login=="serov" && Initial(db),"Начальная настройка недоступна. Войдите заново.");
                    u.PasswordHash=NewHash(password);
                    u.IsEnabled=true;
                    db.SaveChanges();
                }
                Require(u!=null && u.Employee.IsEmployed && u.IsEnabled && Check(password,u.PasswordHash),
                    "Проверьте логин, пароль и доступ к системе.");
                Require(Rights(u)!="", "Администратор должен назначить роль.");
                tx.Commit();
                return u;
            }
        }
        public static string Rights(User u)
        {
            return string.Concat(u.Role.Where(r=>Catalog.Roles.ContainsKey(r.RoleName)).Select(r=>Catalog.Roles[r.RoleName]).OrderBy(x=>x));
        }
        public static void Verify(ProductionLogisticsEntities db, User actor)
        {
            var u=db.User.AsNoTracking().Include(x=>x.Role).Include(x=>x.Employee).SingleOrDefault(x=>x.UserID==actor.UserID);
            Require(u!=null && u.IsEnabled && u.Employee.IsEmployed && u.PasswordHash==actor.PasswordHash &&
                u.EmployeeID==actor.EmployeeID && Rights(u)==Rights(actor), "Доступ изменился. Войдите заново.");
        }

        public static int[] Ids(Field f, object item)
        {
            return ((IEnumerable)f.Read(item)).Cast<object>().Select(o=>(int)Catalog.For(f.Link).Key(o)[0]).OrderBy(i=>i).ToArray();
        }
        static void SetMany(ProductionLogisticsEntities db, object item, Field f, int[] ids)
        {
            var group=f.Read(item);
            f.Property.PropertyType.GetMethod("Clear").Invoke(group,null);
            foreach (var id in ids)
                f.Property.PropertyType.GetMethod("Add").Invoke(group,new[]{db.Set(f.Link).Find(id)});
        }
        public static string[] Next(string state,string rights)
        {
            var s=Catalog.States;
            int n=Array.IndexOf(s,state);
            int[][] map={new[]{1,5,6},new[]{2,5,6,7},new[]{3,7,5,6},new[]{4,7,5,6},
                new int[0],new[]{1,6},new int[0],new[]{1,2,5,6}};
            bool manager=rights.Contains("A") || rights.Contains("M");
            return new[]{state}.Concat(map[n].Where(i=>manager || (n==2 && (i==3||i==7))).Select(i=>s[i])).ToArray();
        }

        // Новое подключение и повторное чтение защищают от потери чужих изменений.
        public static void Save(User actor, PageDef page, object before, Dictionary<string,object> values,
            string password="",bool delete=false)
        {
            using (var db=Open())
            using (var tx=db.Database.BeginTransaction(IsolationLevel.Serializable))
            {
                Verify(db,actor);
                var rights=Rights(actor);
                bool manager=rights.Contains("A") || rights.Contains("M");
                bool qc=page.Type==typeof(ProductionOrder) && !manager;
                Require(page.CanWrite(rights) && (!qc || before!=null && !delete),"Недостаточно прав.");
                var set=db.Set(page.Type);
                var item=before==null ? Activator.CreateInstance(page.Type) : set.Find(page.Key(before));
                Require(item!=null,"Запись удалена. Обновите список.");
                if (before!=null)
                {
                    foreach (var f in page.Fields)
                    {
                        if (f.Multiple) db.Entry(item).Collection(f.Name).Load();
                        Require(f.Multiple ? Ids(f,item).SequenceEqual(Ids(f,before)) : Equals(f.Read(item),f.Read(before)),
                            "Другой сотрудник изменил запись. Обновите список.");
                    }
                    if(item is User) Require(((User)item).PasswordHash==((User)before).PasswordHash,"Пароль изменился. Обновите список.");
                }
                if (item is User) Require(((User)item).UserID!=actor.UserID || !delete,"Нельзя удалить свою учётную запись.");
                if (item is Employee) Require(((Employee)item).EmployeeID!=actor.EmployeeID || !delete,"Нельзя удалить себя.");
                if (delete)
                {
                    if(item is ProductionOrder) Require(((ProductionOrder)item).Status=="Запланирован","Удалить можно только запланированный заказ.");
                    set.Remove(item);
                }
                else
                {
                    foreach(var f in page.Fields)
                    {
                        if (qc && f.Name!="Status" || before!=null && page.Keys.Contains(f.Name)) continue;
                        if(f.Multiple) SetMany(db,item,f,(int[])values[f.Name]);
                        else f.Property.SetValue(item,values[f.Name]);
                    }
                    var u=item as User;
                    if(u!=null)
                    {
                        if(password!="") u.PasswordHash=NewHash(password);
                        Require(!u.IsEnabled || u.PasswordHash!=null && u.Role.Count>0 && db.Employee.Find(u.EmployeeID).IsEmployed,
                            "Для входа нужен работающий сотрудник, пароль и хотя бы одна роль.");
                        Require(u.UserID!=actor.UserID || u.IsEnabled && Rights(u)==rights && u.EmployeeID==actor.EmployeeID,
                            "Нельзя отключить свой доступ, сменить сотрудника или свои роли.");
                    }
                    if(item is Employee)
                    {
                        var e=(Employee)item;
                        Require(e.EmployeeID!=actor.EmployeeID || e.IsEmployed,"Нельзя уволить себя.");
                        if (!e.IsEmployed) foreach(var acc in db.User.Where(a=>a.EmployeeID==e.EmployeeID)) acc.IsEnabled=false;
                    }
                    Validate(db,item,before,rights);
                    if(before==null) set.Add(item);
                }
                db.SaveChanges();
                tx.Commit();
            }
        }

        static void Validate(ProductionLogisticsEntities db,object item,object before,string rights)
        {
            var order=item as ProductionOrder;
            if(order!=null)
            {
                var old=(ProductionOrder)before;
                Require(old==null ? order.Status==Catalog.States[0] : Next(old.Status,rights).Contains(order.Status),
                    "Недопустимый переход статуса.");
                if(old!=null && (old.Status=="Отгружен" || old.Status=="Отменён"))
                    Require(order.OrderNo==old.OrderNo && order.CustomerID==old.CustomerID && order.Quantity==old.Quantity &&
                        order.CreatedOn==old.CreatedOn && order.Deadline==old.Deadline && order.Priority==old.Priority && order.RouteID==old.RouteID,
                        "Закрытый заказ нельзя изменить.");
                Require(order.Quantity>0 && order.Deadline>=order.CreatedOn,"Проверьте количество и срок заказа.");
                Require(old!=null && old.RouteID==order.RouteID || db.TechRoute.Any(t=>t.RouteID==order.RouteID && t.Product.IsActive),
                    "Изделие снято с производства.");
                if(old!=null && old.Status!=order.Status && (order.Status=="Готов к отгрузке" || order.Status=="Отгружен"))
                {
                    Require(!db.ProductionStage.Any(s=>s.ProductionOrderID==order.ProductionOrderID && s.FinishedAt==null)
                        && !db.QualityDefect.Any(d=>d.ProductionStage.ProductionOrderID==order.ProductionOrderID && d.Decision=="Доработка" && d.CorrectedAt==null),
                        "Завершите этапы и закройте замечания ОТК.");
                }
            }
            var st=item as ProductionStage;
            if(st!=null)
            {
                var parent=db.ProductionOrder.Find(st.ProductionOrderID);
                Require(parent.Status!="Отменён" && parent.Status!="Отгружен","Заказ закрыт.");
                Require(db.TechOperation.Find(st.OperationID).RouteID==parent.RouteID,"Выберите операцию маршрута заказа.");
                Require(st.AttemptNo>0 && (!st.FinishedAt.HasValue || st.StartedAt<=st.FinishedAt),"Проверьте попытку и время этапа.");
                if(!st.FinishedAt.HasValue)
                    Require(db.Employee.Find(st.ResponsibleID).IsEmployed && (!st.EquipmentID.HasValue ||
                        db.Equipment.Find(st.EquipmentID.Value).Status=="В работе"),"Сотрудник или оборудование недоступны.");
            }
            var defect=item as QualityDefect;
            if(defect!=null)
            {
                var stage=db.ProductionStage.Include(s=>s.ProductionOrder).Single(s=>s.StageID==defect.StageID);
                Require(defect.Quantity>0 && defect.Quantity<=stage.ProductionOrder.Quantity,"Проверьте количество брака.");
                Require(!defect.CorrectedAt.HasValue || defect.Decision=="Доработка" && defect.CorrectedAt>=defect.FoundAt,
                    "Проверьте решение и время исправления.");
            }
            var r=item as PurchaseReceipt;
            if(r!=null)
            {
                Require(r.GoodQty>=0 && r.DefectQty>=0 && r.GoodQty+r.DefectQty>0,"Введите количество поступившего материала.");
                Require(r.DefectQty>0 ? r.DefectWarehouseID!=null && r.DefectReason!=null : r.DefectWarehouseID==null && r.DefectReason==null,
                    "Склад и причина брака нужны только при наличии брака.");
            }
            var purchase=item as PurchaseOrder;
            if(purchase!=null)
            {
                Require(purchase.ExpectedDate>=purchase.OrderDate,"Поставка не может быть раньше даты заказа.");
                if(before!=null)
                {
                    Require(!db.PurchaseReceipt.Any(x=>x.PurchaseOrderLine.PurchaseOrderID==purchase.PurchaseOrderID && x.ReceivedOn<purchase.OrderDate),
                        "По этому заказу уже есть более ранние приёмки.");
                    Require(purchase.SupplierID==((PurchaseOrder)before).SupplierID ||
                        !db.PurchaseOrderLine.Any(x=>x.PurchaseOrderID==purchase.PurchaseOrderID),
                        "Нельзя менять поставщика после добавления позиций.");
                }
            }
            var line=item as PurchaseOrderLine;
            if(line!=null)
            {
                int supplier=db.PurchaseOrder.Find(line.PurchaseOrderID).SupplierID;
                var terms=db.SupplierMaterial.SingleOrDefault(x=>x.SupplierID==supplier && x.MaterialID==line.MaterialID);
                Require(terms==null || terms.MinBatch<=line.OrderedQty,"Партия меньше минимальной по условиям поставки.");
            }
            var warehouse=item as Warehouse;
            if(warehouse!=null && before!=null && warehouse.WarehouseType!=((Warehouse)before).WarehouseType)
                Require(!db.StockBalance.Any(b=>b.WarehouseID==warehouse.WarehouseID && b.Quantity>0),"На складе есть остатки. Изменить тип нельзя.");
            var work=item as WorkLog;
            if(work!=null) Require(work.StartedAt<work.FinishedAt && !db.WorkLog.Any(l=>l.EmployeeID==work.EmployeeID && l.WorkLogID!=work.WorkLogID
                && l.StartedAt<work.FinishedAt && l.FinishedAt>work.StartedAt),"Проверьте интервал и занятость сотрудника.");
            var usage=item as EquipmentUsageLog;
            if(usage!=null) Require(usage.StartedAt<usage.FinishedAt && !db.EquipmentUsageLog.Any(l=>l.EquipmentID==usage.EquipmentID && l.UsageID!=usage.UsageID
                && l.StartedAt<usage.FinishedAt && l.FinishedAt>usage.StartedAt),"Проверьте интервал и занятость оборудования.");
        }
    }
}
