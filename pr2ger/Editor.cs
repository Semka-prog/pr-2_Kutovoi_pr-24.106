using pr2ger.Model;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace pr2ger
{
    internal sealed class Editor : Window
    {
        readonly Dictionary<string,Func<object>> read=new Dictionary<string,Func<object>>();
        readonly Dictionary<string,ComboBox> combos=new Dictionary<string,ComboBox>();
        readonly TextBlock error=new TextBlock{Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,10)};
        readonly StackPanel fields=new StackPanel{Margin=new Thickness(0,0,16,0)};
        readonly PasswordBox password=new PasswordBox{MaxLength=128};
        readonly PasswordBox repeat=new PasswordBox{MaxLength=128};
        readonly Register data;
        readonly User actor;
        readonly object before;
        readonly PageDef page;

        public Editor(Window owner,User session,Register register,object original,string prefill,int id)
        {
            Owner=owner;
            Resources=owner.Resources;
            actor=session; data=register; page=data.Page;before=original;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Title=page.Title;
            Width=530;MinWidth=405;MinHeight=350;
            Height=Math.Min(SystemParameters.WorkArea.Height-35,260+page.Fields.Length*80+(page.Type==typeof(User)?210:0));
            FontSize=14;Background=Brushes.White;Foreground=owner.Foreground;
            Language=owner.Language;
            var root=new DockPanel{Margin=new Thickness(24,18,14,20)};
            Content=root;
            var heading=new TextBlock{Text=(before==null?"Добавить  /  ":"Изменить  /  ")+Title,
                FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,14)};
            DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
            var bottom=new StackPanel();
            DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            bottom.Children.Add(error);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            bottom.Children.Add(buttons);
            var submit=new Button{Content="Сохранить",Background=Brushes.Teal,Foreground=Brushes.White,IsDefault=true};
            submit.Click+=Save;
            buttons.Children.Add(new Button{Content="Отмена",IsCancel=true});
            buttons.Children.Add(submit);
            root.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=fields});
            string rights=Store.Rights(actor);
            bool statusOnly=page.Type==typeof(ProductionOrder) && !rights.Contains("A") && !rights.Contains("M");
            var controls=new Dictionary<string,FrameworkElement>();
            foreach(var f in page.Fields)
            {
                LabelFor(f.Caption+(f.Optional?"":" *"));
                object initial=before==null?null:f.Read(before);
                if(f.Name==prefill)initial=id;
                if(before==null && (f.Name=="ReceivedBy" || f.Name=="InspectorID" || f.Name=="ResponsibleID")) initial=actor.EmployeeID;
                var input=ControlFor(f,initial);
                input.Margin=new Thickness(0,0,0,10);
                input.IsEnabled=!(before!=null && page.Keys.Contains(f.Name) || statusOnly && f.Name!="Status");
                controls[f.Name]=input;
                fields.Children.Add(input);
            }
            if(page.Type==typeof(User))
            {
                LabelFor("Новый пароль · от 8 символов"+(before!=null?" (пусто — без смены)":""));
                fields.Children.Add(password);
                LabelFor("Подтверждение пароля");fields.Children.Add(repeat);
            }
            if(page.Type==typeof(PurchaseOrderLine))
            {
                var purchase=combos["PurchaseOrderID"];
                var material=combos["MaterialID"];
                var info=new TextBlock{Foreground=Brushes.Teal,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)};
                fields.Children.Insert(4,info);
                var qty=(TextBox)controls["OrderedQty"];
                var price=(TextBox)controls["UnitPrice"];
                Action<bool> details=fill=>{
                    var p=purchase.SelectedItem as Choice;var m=material.SelectedItem as Choice;
                    if(p==null || m==null){info.Text="Выберите закупку и материал.";return;}
                    try
                    {
                        using(var db=Store.Open())
                        {
                            Store.Verify(db,actor);
                            var supplier=db.PurchaseOrder.Find(p.Id).SupplierID;
                            var terms=db.SupplierMaterial.SingleOrDefault(x=>x.SupplierID==supplier && x.MaterialID==m.Id);
                            var market=db.Material.Find(m.Id).MarketPrice;
                            var amount=Math.Round(market*(1-(terms==null?0:terms.DiscountPct)/100m),2,MidpointRounding.AwayFromZero);
                            info.Text=terms==null?"Рыночная цена "+market.ToString("N2")+" ₽. Индивидуальные условия не заданы.":
                                "Мин. партия "+terms.MinBatch.ToString("0.###")+"  ·  Скидка "+terms.DiscountPct.ToString("0.##")+"%  ·  Срок "+terms.LeadDays+" дн.";
                            if(fill){price.Text=amount.ToString("0.00");if(terms!=null && qty.Text=="")qty.Text=terms.MinBatch.ToString("0.###");}
                        }
                    }
                    catch(Exception ex){error.Text=MainWindow.Explain(ex);}
                };
                purchase.SelectionChanged+=(s,e)=>details(true);
                material.SelectionChanged+=(s,e)=>details(true);
                details(false);
            }
            if(page.Type==typeof(ProductionStage))
            {
                var parent=combos["ProductionOrderID"];
                var op=combos["OperationID"];
                Action refresh=()=>{
                    var p=parent.SelectedItem as Choice;var old=op.SelectedItem;
                    op.ItemsSource=data.Lists[typeof(TechOperation)].Values.Where(x=>p!=null && x.Parent==p.Parent).OrderBy(x=>x.Name).ToList();
                    op.SelectedItem=old;
                };
                parent.SelectionChanged+=(s,e)=>refresh();refresh();
            }
            if(page.Type==typeof(PurchaseReceipt))
            {
                var line=combos["LineID"];
                var note=new TextBlock{Foreground=Brushes.Teal,Margin=new Thickness(0,0,0,8)};
                fields.Children.Insert(2,note);
                Action refresh=()=>{
                    var v=line.SelectedItem as Choice;
                    var old=before as PurchaseReceipt;
                    note.Text=v==null?"Выберите позицию закупки":"Можно принять до "+
                        (data.Pending[v.Id]+(old!=null && old.LineID==v.Id?old.GoodQty+old.DefectQty:0)).ToString("0.###");
                };
                line.SelectionChanged+=(s,e)=>refresh();refresh();
            }
        }
        void LabelFor(string caption)
        {
            fields.Children.Add(new TextBlock{Text=caption,Margin=new Thickness(0,2,0,5),FontWeight=FontWeights.SemiBold});
        }
        FrameworkElement ControlFor(Field f,object value)
        {
            string key=f.Name;
            if(f.Multiple)
            {
                var box=new WrapPanel();
                var selected=before==null?new int[0]:Store.Ids(f,before);
                foreach(var choice in data.Lists[f.Link].Values)
                    box.Children.Add(new CheckBox{Content=choice.Name,Tag=choice.Id,IsChecked=selected.Contains(choice.Id),Margin=new Thickness(0,5,16,6)});
                read[key]=()=>box.Children.OfType<CheckBox>().Where(c=>c.IsChecked==true).Select(c=>(int)c.Tag).ToArray();
                return box;
            }
            if(f.Link!=null || f.Options!=null)
            {
                var combo=combos[key]=new ComboBox{IsTextSearchEnabled=true,MaxDropDownHeight=280};
                if(f.Link!=null)
                {
                    var all=data.Lists[f.Link].Values.OrderBy(x=>x.Name).ToList();
                    if(f.Link==typeof(Warehouse)) all.RemoveAll(x=>(x.Tag=="Брак")!=(key=="DefectWarehouseID"));
                    if(f.Optional)all.Insert(0,new Choice{Name="— Нет —"});
                    combo.ItemsSource=all;
                    combo.SelectedItem=all.FirstOrDefault(x=>x.Id==(int)(value??0));
                    read[key]=()=>{
                        var v=combo.SelectedItem as Choice;
                        Store.Require(f.Optional || v!=null && v.Id!=0,"Выберите значение поля «"+f.Caption+"».");
                        return v==null || v.Id==0?null:(object)v.Id;
                    };
                }
                else
                {
                    string[] options=f.Options;
                    if(page.Type==typeof(ProductionOrder) && key=="Status")
                        options=before==null?new[]{Catalog.States[0]}:Store.Next((string)value,Store.Rights(actor));
                    combo.ItemsSource=options;
                    if(f.Kind==typeof(bool))combo.SelectedIndex=(bool)(value??true)?0:1;
                    else combo.SelectedItem=value??options[0];
                    read[key]=()=>f.Kind==typeof(bool)?(object)(combo.SelectedIndex==0):combo.SelectedItem;
                }
                return combo;
            }
            if(f.Kind==typeof(DateTime))
            {
                var panel=new DockPanel();
                DateTime? initial=(DateTime?)value;
                if(!initial.HasValue && !f.Optional) initial=DateTime.Now;
                var time=new TextBox{Width=106,Text=(initial??DateTime.Now).ToString("HH:mm:ss"),ToolTip="ЧЧ:ММ:СС",Margin=new Thickness(8,0,0,0)};
                if(f.WithTime){DockPanel.SetDock(time,Dock.Right);panel.Children.Add(time);}
                var picker=new DatePicker{SelectedDate=initial,MinHeight=34,VerticalContentAlignment=VerticalAlignment.Center};
                panel.Children.Add(picker);
                read[key]=()=>{
                    if(!picker.SelectedDate.HasValue && f.Optional)return null;
                    Store.Require(picker.SelectedDate.HasValue,"Укажите дату в поле «"+f.Caption+"».");
                    var d=picker.SelectedDate.Value.Date;
                    if(f.WithTime)
                    {
                        DateTime t;
                        Store.Require(DateTime.TryParseExact(time.Text.Trim(),new[]{"H:mm","H:mm:ss"},CultureInfo.InvariantCulture,DateTimeStyles.None,out t),
                            "Введите время в формате ЧЧ:ММ или ЧЧ:ММ:СС.");
                        d=d.Add(t.TimeOfDay);
                    }
                    return d;
                };
                return panel;
            }
            var input=new TextBox{Text=value==null?"":data.Format(f,before)};
            if(value==null && (key=="AttemptNo" || key=="VersionNo")) input.Text="1";
            if(value==null && new[]{"DefectQty","GoodQty","MinimumStock","DiscountPct","LeadDays"}.Contains(key)) input.Text="0";
            read[key]=()=>{
                var s=input.Text.Trim();
                if(s.Length==0 && f.Optional)return null;
                Store.Require(s.Length>0,"Заполните поле «"+f.Caption+"».");
                if(f.Kind==typeof(int))
                {
                    int n;Store.Require(int.TryParse(s,out n) && (n>0 || n==0 && key=="LeadDays"),"Проверьте целое число в поле «"+f.Caption+"».");
                    return n;
                }
                if(f.Kind==typeof(decimal))
                {
                    decimal d;
                    Store.Require(decimal.TryParse(s.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out d),
                        "Введите неотрицательное число в поле «"+f.Caption+"».");
                    int digits=new[]{"QuantityPerUnit","MinimumStock","GoodQty","DefectQty","MinBatch","OrderedQty"}.Contains(key)?3:2;
                    Store.Require(Math.Round(d,digits)==d,"Допустимо знаков после запятой в поле «"+f.Caption+"» — "+digits+".");
                    return d;
                }
                return s;
            };
            return input;
        }
        void Save(object sender,RoutedEventArgs e)
        {
            try
            {
                Store.Require(password.Password==repeat.Password,"Пароли не совпадают.");
                var values=read.ToDictionary(p=>p.Key,p=>p.Value());
                Store.Save(actor,page,before,values,password.Password);
                DialogResult=true;
            }
            catch(Exception err){error.Text=MainWindow.Explain(err);}
        }
    }
}
