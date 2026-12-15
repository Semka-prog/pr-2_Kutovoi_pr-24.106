using pr2ger.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace pr2ger
{
    // Описание полей для списка, формы, фильтра и внешних ключей.
    internal class Field
    {
        public PropertyInfo Property;
        public string Name, Caption;
        public string[] Options;
        public Type Link;
        public bool Optional, WithTime, Multiple;
        public Type Kind;
        public Field(Type type, string spec)
        {
            var a = spec.Split(':');
            Name = a[0];
            Caption = a[1];
            Property = type.GetProperty(Name);
            var t = Property.PropertyType;
            Kind = Nullable.GetUnderlyingType(t) ?? t;
            Optional = Kind != t || Name == "DefectReason" || Name == "Description" && type == typeof(Product);
            WithTime = Name.EndsWith("At");
            Multiple = t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ICollection<>);
            if (a.Length == 3)
            {
                if (a[2].StartsWith("@"))
                    Link = typeof(Product).Assembly.GetType("pr2ger.Model." + a[2].Substring(1), true);
                else Options = a[2].Split('|');
            }
        }
        public object Read(object obj) { return Property.GetValue(obj); }
    }

    internal class PageDef
    {
        public Type Type;
        public string Group, Title, Readers, Writers;
        public string[] Keys;
        public Field[] Fields;
        public object[] Key(object o) { return Keys.Select(k => Type.GetProperty(k).GetValue(o)).ToArray(); }
        public bool CanRead(string rights) { return rights.Contains("A") || Readers.Intersect(rights).Any() || CanWrite(rights); }
        public bool CanWrite(string rights) { return Writers != "" && (rights.Contains("A") || Writers.Intersect(rights).Any()); }
    }

    internal static class Catalog
    {
        public static readonly List<PageDef> Pages = new List<PageDef>();
        public static PageDef For(Type t) { return Pages.Single(x => x.Type == t); }
        static void Add<T>(string group, string title, string keys, string read, string write, string spec)
        {
            Pages.Add(new PageDef { Group=group, Title=title, Type=typeof(T), Keys=keys.Split(','),
                Readers=read, Writers=write, Fields=spec.Split(';').Select(s=>new Field(typeof(T),s)).ToArray() });
        }
        public static readonly Dictionary<string,string> Roles = new Dictionary<string,string> {
            {"Администратор","A"},{"Мастер","M"},{"Кладовщик","W"},{"Контролёр ОТК","Q"},
            {"Менеджер закупок","P"},{"Оператор","O"}
        };
        public static readonly string[] States = { "Запланирован","В работе","На контроле качества",
            "Готов к отгрузке","Отгружен","Приостановлен","Отменён","Возврат на доработку" };
        static Catalog()
        {
            const string prod="Производство", buy="Закупки", stock="Склады", tech="Технологии",
                staff="Персонал", eq="Оборудование", refData="Справочники", access="Доступ";
            Add<ProductionOrder>(prod,"Заказы","ProductionOrderID","O","MQ",
                "OrderNo:№ заказа;Status:Статус:"+string.Join("|",States)+";CustomerID:Клиент:@Customer;RouteID:Изделие и маршрут:@TechRoute;Quantity:Количество;Priority:Приоритет:Средний|Высокий|Низкий;CreatedOn:Дата заказа;Deadline:Срок");
            Add<ProductionStage>(prod,"Этапы","StageID","Q","MO",
                "ProductionOrderID:Заказ:@ProductionOrder;OperationID:Операция:@TechOperation;AttemptNo:Попытка;ResponsibleID:Ответственный:@Employee;EquipmentID:Оборудование:@Equipment;StartedAt:Начало;FinishedAt:Окончание");
            Add<QualityDefect>(prod,"Контроль качества","DefectID","O","MQ",
                "StageID:Этап:@ProductionStage;FoundAt:Выявлен;InspectorID:Контролёр:@Employee;Description:Дефект;Quantity:Количество;Decision:Решение:Доработка|Списание;CorrectedAt:Исправлен");
            Add<WorkLog>(prod,"Трудозатраты","WorkLogID","","MO",
                "StageID:Этап:@ProductionStage;EmployeeID:Сотрудник:@Employee;StartedAt:Начало;FinishedAt:Окончание");
            Add<EquipmentUsageLog>(prod,"Работа техники","UsageID","","MO",
                "StageID:Этап:@ProductionStage;EquipmentID:Оборудование:@Equipment;StartedAt:Начало;FinishedAt:Окончание");
            Add<PurchaseOrder>(buy,"Заказы поставщикам","PurchaseOrderID","W","P",
                "OrderNo:№ закупки;SupplierID:Поставщик:@Supplier;OrderDate:Дата заказа;ExpectedDate:Поставка");
            Add<PurchaseOrderLine>(buy,"Позиции","LineID","W","P",
                "PurchaseOrderID:Закупка:@PurchaseOrder;MaterialID:Материал:@Material;OrderedQty:Заказано;UnitPrice:Цена, ₽");
            Add<PurchaseReceipt>(buy,"Приёмка","ReceiptID","P","W",
                "LineID:Позиция заказа:@PurchaseOrderLine;ReceivedOn:Дата;ReceivedBy:Принял:@Employee;WarehouseID:Склад:@Warehouse;GoodQty:Годные;DefectQty:Брак;DefectWarehouseID:Склад брака:@Warehouse;DefectReason:Причина брака");
            Add<Supplier>(buy,"Поставщики","SupplierID","W","P",
                "SupplierName:Поставщик;INN:ИНН;Phone:Телефон;Email:Почта;ReliabilityRating:Рейтинг от 0 до 5;PaymentTerms:Условия оплаты");
            Add<SupplierMaterial>(buy,"Условия поставок","SupplierID,MaterialID","W","P",
                "SupplierID:Поставщик:@Supplier;MaterialID:Материал:@Material;LeadDays:Срок, дней;MinBatch:Мин. партия;DiscountPct:Скидка, %");
            Add<StockBalance>(stock,"Остатки","WarehouseID,MaterialID","MWP","",
                "WarehouseID:Склад:@Warehouse;MaterialID:Материал:@Material;Quantity:Остаток");
            Add<Warehouse>(stock,"Склады","WarehouseID","MP","W",
                "WarehouseName:Склад;WarehouseType:Тип:Основной|Временный|Брак");
            Add<Product>(tech,"Продукция","ProductID","QOPW","M",
                "Article:Артикул;ProductName:Наименование;CategoryID:Категория:@Category;UnitID:Ед. изм.:@UnitOfMeasure;IsActive:В производстве:Активен|Снят с производства;Description:Описание");
            Add<BillOfMaterials>(tech,"Состав изделий","ProductID,MaterialID","OPW","M",
                "ProductID:Изделие:@Product;MaterialID:Материал:@Material;QuantityPerUnit:На единицу");
            Add<TechRoute>(tech,"Маршруты","RouteID","QO","M",
                "ProductID:Изделие:@Product;RouteName:Маршрут;VersionNo:Версия");
            Add<TechOperation>(tech,"Операции","OperationID","QO","M",
                "RouteID:Маршрут:@TechRoute;StepNo:Шаг;OperationName:Операция;StandardMinutes:Норма, мин");
            Add<Material>(refData,"Материалы","MaterialID","MQOW","P",
                "Code:Код;MaterialName:Наименование;MaterialType:Тип:Сырьё|Комплектующее;UnitID:Ед. изм.:@UnitOfMeasure;MinimumStock:Мин. остаток;MarketPrice:Цена, ₽");
            Add<Customer>(refData,"Клиенты","CustomerID","","M","CustomerName:Клиент;Phone:Телефон");
            Add<Category>(refData,"Категории","CategoryID","P","M","CategoryName:Название");
            Add<UnitOfMeasure>(refData,"Единицы измерения","UnitID","W","MP","Symbol:Обозначение");
            Add<Employee>(staff,"Сотрудники","EmployeeID","","A",
                "PersonnelNo:Таб. номер;FullName:ФИО;JobTitle:Должность;DepartmentID:Отдел:@Department;Qualification:Квалификации:@Qualification;PayType:Оплата:Почасовая|Оклад;PayRate:Ставка, ₽;IsEmployed:Статус:Работает|Уволен");
            Add<Department>(staff,"Отделы","DepartmentID","","A","DepartmentName:Название");
            Add<Qualification>(staff,"Квалификации","QualificationID","","A","QualificationName:Название");
            Add<Equipment>(eq,"Оборудование","EquipmentID","QO","M",
                "InventoryNo:Инв. номер;Model:Модель;EquipmentType:Тип;Status:Статус:В работе|В ремонте|На ТО|Списано;CommissionedOn:Ввод в эксплуатацию;Specifications:Характеристики");
            Add<MaintenanceSchedule>(eq,"График ТО","MaintenanceID","O","M",
                "EquipmentID:Оборудование:@Equipment;PlannedOn:План;WorkDescription:Работы;CompletedOn:Выполнено");
            Add<User>(access,"Пользователи","UserID","","A",
                "LoginName:Логин;EmployeeID:Сотрудник:@Employee;Role:Роли:@Role;IsEnabled:Доступ:Активен|Отключён");
            Add<Role>(access,"Роли","RoleID","A","","RoleName:Название");
        }
    }
}
