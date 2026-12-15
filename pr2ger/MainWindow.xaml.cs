using pr2ger.Model;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity.Validation;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace pr2ger
{
    public partial class MainWindow : Window
    {
        User actor;
        string rights;
        Register current;
        bool setup,ready,busy;
        Field filterField;
        List<PageDef> pages;
        public MainWindow()
        {
            Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
            InitializeComponent();
            PreviewKeyDown+=(s,e)=> { if(e.Key==Key.F5 && actor!=null) Reload(s,e); };
        }
        static Brush Ink(string code) { return (Brush)new BrushConverter().ConvertFromString(code); }
        static Visibility ShowIf(bool ok) {return ok?Visibility.Visible:Visibility.Collapsed;}
        internal static string Explain(Exception e)
        {
            if(e is DbEntityValidationException) return "Проверьте заполнение и длину полей. "+
                string.Join(", ",((DbEntityValidationException)e).EntityValidationErrors.SelectMany(x=>x.ValidationErrors).Select(x=>x.PropertyName));
            var root=e.GetBaseException();
            var sql=root as SqlException;
            if(sql!=null)
            {
                if(sql.Number==2627 || sql.Number==2601) return "Такая запись уже существует. Проверьте уникальные поля.";
                if(sql.Number==547) return "Нарушена связь или ограничение. Проверьте значения и связанные записи.";
                if(sql.Number==8152 || sql.Number==2628 || sql.Number==8115) return "Превышена длина поля или допустимое значение числа.";
                if(sql.Number<50000) return "Ошибка SQL Server ("+sql.Number+"). Проверьте подключение и доступ к ProductionLogistics.";
            }
            return root.Message;
        }
        async void Start(object sender,RoutedEventArgs e)
        {
            Enter.IsEnabled=false; ready=false;
            LoginError.Text=LoginHelp.Text=LoginBox.Text=Password.Password=Confirm.Password="";
            LoginHeader.Text="Подключение…";
            ConfirmBlock.Visibility=Visibility.Collapsed;
            try
            {
                setup=await Task.Run(()=>Store.FirstRun());
                LoginHeader.Text=setup?"Первый запуск":"Вход в систему";
                LoginHelp.Text=setup?"Создайте пароль администратора. Используйте не менее 8 символов.":"Введите данные своей учётной записи.";
                LoginBox.IsReadOnly=setup;
                if(setup) LoginBox.Text="serov";
                ConfirmBlock.Visibility=ShowIf(setup);
                Enter.Content=setup?"Создать пароль и войти":"Войти";
                ready=true;
                if(setup) Password.Focus(); else LoginBox.Focus();
            }
            catch(Exception err){LoginHeader.Text="Нет подключения";LoginError.Text=Explain(err);Enter.Content="Повторить";}
            finally {Enter.IsEnabled=true;}
        }
        async void SignIn(object sender,RoutedEventArgs e)
        {
            if(!ready){Start(sender,e);return;}
            Enter.IsEnabled=false;
            try
            {
                string name=LoginBox.Text.Trim(),pwd=Password.Password;
                Store.Require(!setup || pwd==Confirm.Password,"Пароли не совпадают.");
                actor=await Task.Run(()=>Store.Login(name,pwd,setup));
                rights=Store.Rights(actor);
                Who.Text=actor.Employee.FullName;
                RoleText.Text=string.Join(", ",actor.Role.Select(x=>x.RoleName));
                pages=Catalog.Pages.Where(p=>p.CanRead(rights)).ToList();
                if(rights=="W") pages=pages.OrderByDescending(p=>p.Type==typeof(PurchaseReceipt)).ToList();
                if(rights=="Q") pages=pages.OrderByDescending(p=>p.Type==typeof(QualityDefect)).ToList();
                if(rights=="O") pages=pages.OrderByDescending(p=>p.Type==typeof(ProductionStage)).ToList();
                Password.Clear(); Confirm.Clear();
                Gate.Visibility=Visibility.Collapsed;
                Workspace.Visibility=Visibility.Visible;
                Open(pages.First());
            }
            catch(Exception err){LoginError.Text=Explain(err);Password.Clear();Confirm.Clear();}
            finally {Enter.IsEnabled=true;}
        }
        void Logout(object sender,RoutedEventArgs e)
        {
            actor=null;current=null;Rows.ItemsSource=null;
            Menu.Children.Clear();Sections.Children.Clear();Actions.Children.Clear();Filter.ItemsSource=null;Search.Clear();
            Workspace.Visibility=Visibility.Collapsed; Gate.Visibility=Visibility.Visible;Start(sender,e);
        }
        Button Btn(string label,Action action)
        {
            var b=new Button{Content=label};
            b.Click+=(s,e)=>action();
            return b;
        }
        void Navigate(PageDef page)
        {
            Menu.Children.Clear();Sections.Children.Clear();
            Heading.Text=page.Group;
            var symbols=new Dictionary<string,string>{{"Производство","\uE80F"},{"Закупки","\uE7BF"},{"Склады","\uE7B8"},
                {"Технологии","\uE8B7"},{"Справочники","\uE8FD"},{"Персонал","\uE716"},{"Оборудование","\uE713"},{"Доступ","\uE72E"}};
            foreach(var group in pages.GroupBy(x=>x.Group))
            {
                var b=Btn(group.Key,()=>Open(group.First()));
                var line=new StackPanel{Orientation=Orientation.Horizontal};
                line.Children.Add(new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=symbols[group.Key],Width=28,VerticalAlignment=VerticalAlignment.Center});
                line.Children.Add(new TextBlock{Text=group.Key});
                b.Content=line;
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.Margin=new Thickness(0,0,6,6);
                b.Padding=new Thickness(14,12,8,12);
                b.Background=Ink(group.Key==page.Group?"#007D73":"#102A43");
                b.Foreground=Ink(group.Key==page.Group?"#FFFFFF":"#C9DDE9");
                Menu.Children.Add(b);
            }
            foreach(var p in pages.Where(x=>x.Group==page.Group))
            {
                var b=Btn(p.Title,()=>Open(p));
                b.Margin=new Thickness(0,0,6,6);
                if(p==page){b.Background=Ink("#203F59");b.Foreground=Brushes.White;}
                Sections.Children.Add(b);
            }
        }
        void Card(string label,object value)
        {
            var panel=new StackPanel();
            panel.Children.Add(new TextBlock{Text=label,Foreground=Ink("#56718B"),FontSize=13});
            panel.Children.Add(new TextBlock{Text=value.ToString(),Foreground=Ink("#00776D"),FontSize=24,FontWeight=FontWeights.SemiBold});
            Metrics.Children.Add(new Border{Background=Brushes.White,CornerRadius=new CornerRadius(10),Padding=new Thickness(16,10,12,10),Margin=new Thickness(0,0,8,6),Child=panel});
        }
        void Summary()
        {
            var items=current.Items.Values;
            var t=current.Page.Type;
            Metrics.Children.Clear();
            Hint.Text=current.Page.CanWrite(rights)?"Для изменения записи выберите строку и нажмите «Изменить».":"Просмотр данных";
            if(t==typeof(ProductionOrder))
            {
                var a=items.Cast<ProductionOrder>().ToList();
                var active=a.Where(x=>x.Status!="Отменён" && x.Status!="Отгружен").ToList();
                Card("Открытые заказы",active.Count);Card("В работе",a.Count(x=>x.Status=="В работе"));
                Card("На доработке",a.Count(x=>x.Status=="Возврат на доработку"));Card("Просрочено",active.Count(x=>x.Deadline<DateTime.Today));
                Hint.Text="Выберите заказ, чтобы проверить потребность в материалах или назначить этап.";
            }
            if(t==typeof(PurchaseOrder))
            {
                var orders=current.Table.Rows.Cast<DataRow>().ToList();
                Card("Заказы поставщикам",orders.Count);
                Card("Частичные поставки",orders.Count(x=>(string)x["Delivery"]=="Частично получен"));
                Card("Получено полностью",orders.Count(x=>(string)x["Delivery"]=="Получен"));
                Hint.Text="Выберите закупку для просмотра позиций и оформления поставки.";
            }
            if(t==typeof(PurchaseOrderLine))
            {
                Card("Позиций",items.Count);Card("Ожидают поставки",current.Pending.Values.Count(x=>x>0));
                Card("Стоимость, ₽",items.Cast<PurchaseOrderLine>().Sum(x=>x.OrderedQty*x.UnitPrice).ToString("N2"));
                Hint.Text="Ожидаемое количество учитывает годные и бракованные материалы.";
            }
            if(t==typeof(PurchaseReceipt)) Hint.Text="Для частичной поставки добавьте новую приёмку. Остатки обновятся автоматически.";
            if(t==typeof(StockBalance)) Hint.Text="Остатки меняются при приёмке. Минимум сравнивается отдельно по каждому складу.";
            if(t==typeof(User)) Hint.Text="Чтобы открыть доступ, назначьте роли, задайте пароль и выберите «Активен».";
            if(t==typeof(Role)) Hint.Text="Набор ролей фиксирован. Назначайте их в карточке пользователя.";
        }
        void Open(PageDef page,bool preserve=false,string search="")
        {
            if(busy)return;
            busy=true;
            Cursor=Cursors.Wait;
            try
            {
                var data=new Register(actor,page);
                string last=preserve ? Filter.SelectedItem as string : null;
                if(preserve) search=Search.Text;
                current=null; Rows.ItemsSource=null;
                Navigate(page);Rows.Columns.Clear();
                foreach(DataColumn c in data.Table.Columns)
                {
                    var bind=new Binding("["+c.ColumnName+"]"){Mode=BindingMode.OneWay};
                    if(c.DataType==typeof(DateTime)) bind.StringFormat=c.ColumnName.EndsWith("At")?"dd.MM.yyyy HH:mm":"dd.MM.yyyy";
                    if(c.DataType==typeof(decimal)) bind.StringFormat="N"+(new[]{"Total","Cost","UnitPrice","PayRate","MarketPrice"}.Contains(c.ColumnName)?"2":"3");
                    Rows.Columns.Add(new DataGridTextColumn{Header=c.Caption,Binding=bind,SortMemberPath=c.ColumnName,MinWidth=86,
                        Width=new DataGridLength(1,DataGridLengthUnitType.Auto)});
                }
                filterField=page.Fields.FirstOrDefault(x=>x.Name=="Status")??page.Fields.FirstOrDefault(x=>x.Options!=null)
                    ??page.Fields.FirstOrDefault(x=>x.Link!=null && !x.Multiple);
                Filter.Visibility=ShowIf(filterField!=null);
                if(filterField!=null)
                {
                    var options=new[]{"Все"}.Concat(data.Table.Rows.Cast<DataRow>().Select(r=>r[filterField.Name].ToString()).Distinct().OrderBy(x=>x)).ToList();
                    Filter.ItemsSource=options;Filter.SelectedItem=last!=null && options.Contains(last)?last:"Все";Filter.ToolTip=filterField.Caption;
                }
                Search.Text=search;
                current=data;
                bool can=page.CanWrite(rights);
                bool onlyStatus=page.Type==typeof(ProductionOrder) && !rights.Contains("A") && !rights.Contains("M");
                Create.Visibility=Remove.Visibility=ShowIf(can && !onlyStatus);Edit.Visibility=ShowIf(can);
                Edit.Content=onlyStatus?"Статус":"Изменить";
                Summary();Apply();
            }
            catch(Exception err){MessageBox.Show(this,Explain(err),"Не удалось открыть список");}
            finally{busy=false;Cursor=null;}
        }
        void Reload(object sender,RoutedEventArgs e){if(current!=null)Open(current.Page,true);else if(pages!=null)Open(pages.First());}
        void Changed(object sender,RoutedEventArgs e){if(!busy && current!=null)Apply();}
        void Apply()
        {
            var table=current.Table;
            var keyword=Search.Text.Trim();
            Func<DataRow,bool> matches=r=>(filterField==null || Filter.SelectedIndex<=0 || r[filterField.Name].ToString()==(string)Filter.SelectedItem)
                && (keyword=="" || r.ItemArray.Any(v=>v.ToString().IndexOf(keyword,StringComparison.CurrentCultureIgnoreCase)>=0));
            Rows.ItemsSource=table.AsEnumerable().Where(matches).AsDataView();
            CountLabel.Text="Показано "+Rows.Items.Count+" из "+table.Rows.Count;
            Empty.Text=Rows.Items.Count==0?(table.Rows.Count==0?"Записей пока нет":"Совпадений нет"):"";
            if(Rows.Items.Count>0)Rows.SelectedIndex=0;
            SelectRow(null,null);
        }
        object Selected
        {
            get {
                var view=Rows.SelectedItem as DataRowView;
                return current!=null && view!=null && current.Items.ContainsKey(view.Row)?current.Items[view.Row]:null;
            }
        }
        void SelectRow(object sender,SelectionChangedEventArgs e)
        {
            if(Actions==null)return;
            Actions.Children.Clear();
            var item=Selected;
            Edit.IsEnabled=Remove.IsEnabled=item!=null;
            if(item==null)return;
            var id=(int)current.Page.Key(item)[0];
            if(item is ProductionOrder)
            {
                var order=(ProductionOrder)item;
                if(rights.IndexOfAny("AM".ToCharArray())>=0)
                    Actions.Children.Add(Btn("Материалы",()=>Demand(order)));
                Actions.Children.Add(Btn("Этапы заказа",()=>Open(Catalog.For(typeof(ProductionStage)),false,order.OrderNo+" ·")));
                Related<ProductionStage>("Назначить этап","ProductionOrderID",id);
            }
            if(item is ProductionStage) Related<QualityDefect>("Зафиксировать брак","StageID",id);
            if(item is PurchaseOrder)
            {
                Actions.Children.Add(Btn("Позиции заказа",()=>Open(Catalog.For(typeof(PurchaseOrderLine)),false,((PurchaseOrder)item).OrderNo+" ·")));
                Related<PurchaseOrderLine>("Добавить позицию","PurchaseOrderID",id);
            }
            if(item is PurchaseOrderLine && current.Pending[id]>0)Related<PurchaseReceipt>("Принять поставку","LineID",id);
            if(item is TechRoute)Related<TechOperation>("Добавить операцию","RouteID",id);
            if(item is Product)Related<BillOfMaterials>("Добавить материал","ProductID",id);
            if(item is Equipment)Related<MaintenanceSchedule>("Назначить ТО","EquipmentID",id);
        }
        void Related<T>(string text,string key,int id)
        {
            var page=Catalog.For(typeof(T));
            if(page.CanWrite(rights))Actions.Children.Add(Btn(text,()=>Modify(null,page,key,id)));
        }
        void AddClick(object s,RoutedEventArgs e){Modify(null,current.Page);}
        void EditClick(object s,RoutedEventArgs e){if(Selected!=null)Modify(Selected,current.Page);}
        void DoubleClick(object s,MouseButtonEventArgs e)
        {
            if(current!=null && current.Page.CanWrite(rights) && ItemsControl.ContainerFromElement(Rows,e.OriginalSource as DependencyObject) is DataGridRow)EditClick(s,e);
        }
        void Modify(object item,PageDef page,string key=null,int id=0)
        {
            try
            {
                var data=page==current.Page ? current : new Register(actor,page);
                var dialog=new Editor(this,actor,data,item,key,id);
                if(dialog.ShowDialog()==true)
                {
                    if(item is User && ((User)item).UserID==actor.UserID) Logout(null,null);
                    else Open(current.Page,item!=null || page!=current.Page);
                }
            }
            catch(Exception err){MessageBox.Show(this,Explain(err),"Запись");}
        }
        void DeleteClick(object s,RoutedEventArgs e)
        {
            if(Selected==null)return;
            var page=current.Page;
            if(MessageBox.Show(this,"Удалить запись «"+current.Format(page.Fields[0],Selected)+"»?","Удаление",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{Store.Save(actor,page,Selected,null,delete:true);Open(page,true);}
            catch(Exception err){MessageBox.Show(this,Explain(err),"Удаление");}
        }
        void Demand(ProductionOrder order)
        {
            try
            {
                using(var db=Store.Open())
                {
                    Store.Verify(db,actor);
                    var rows=db.BillOfMaterials.Where(b=>b.Product.TechRoute.Any(t=>t.RouteID==order.RouteID))
                        .Select(b=>new{b.Material.MaterialName,b.Material.UnitOfMeasure.Symbol,Need=b.QuantityPerUnit*order.Quantity,
                            OnHand=b.Material.StockBalance.Where(z=>z.Warehouse.WarehouseType!="Брак").Sum(z=>(decimal?)z.Quantity)??0})
                        .ToList().Select(b=>new{Материал=b.MaterialName,Единица=b.Symbol,Потребность=b.Need,Доступно=b.OnHand,Дефицит=Math.Max(0,b.Need-b.OnHand)}).ToList();
                    Store.Require(rows.Count>0,"Заполните состав изделия в разделе «Технологии».");
                    new Window{Owner=this,Title="Потребность по заказу "+order.OrderNo+" · без резерва и списания",Width=775,Height=420,
                        WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new DataGrid{ItemsSource=rows,IsReadOnly=true,
                        AutoGenerateColumns=true,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,RowHeight=40,Margin=new Thickness(15),Background=Brushes.White}}.ShowDialog();
                }
            }
            catch(Exception err){MessageBox.Show(this,Explain(err),"Материалы");}
        }
    }
}
