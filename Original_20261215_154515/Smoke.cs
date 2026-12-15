using pr2ger.Model;
using System;
using System.Linq;
using System.Data.Entity;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Reflection;
namespace pr2ger
{
 public partial class MainWindow {
   public static string Log;
   static void Say(string s){ System.IO.File.AppendAllText(Log,s+Environment.NewLine); }
   static void Check(bool test,string label){if(!test)throw new Exception(label);Say(label+" OK");}
   static void Fail(Action a,string label){try{a();}catch(InvalidOperationException){Say(label+" OK");return;}throw new Exception(label);}
   static Dictionary<string,object> Values(PageDef p,object o){return p.Fields.ToDictionary(f=>f.Name,f=>f.Multiple?(object)Store.Ids(f,o):f.Read(o));}
   [STAThread] public static void Main(string[] args){
    Log=args[0];
    try{
     var app=new App();app.InitializeComponent();
     var w=new MainWindow();
     w.Loaded-=w.Start;
     Check(Store.FirstRun(),"First run");
     var pwd=Guid.NewGuid().ToString();
     var u=Store.Login("serov",pwd,true);
     Check(Store.Rights(Store.Login("serov",pwd,false))=="A","Admin");
     Fail(()=>Store.Login("serov","bad",false),"Reject wrong password");
     w.actor=u; w.rights="A"; w.pages=Catalog.Pages;
     w.Gate.Visibility=Visibility.Collapsed;w.Workspace.Visibility=Visibility.Visible;
     w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-9000;w.ShowActivated=false;w.Show();
     foreach(var p in Catalog.Pages){
        Say("Testing "+p.Type.Name);
        var reg=new Register(u,p);
        var r=reg.Items.Values.First();
        if(p.CanWrite("A")){
         var blank=new Editor(w,u,reg,null,null,0);
         var edit=new Editor(w,u,reg,r,null,0);
         var reads=(Dictionary<string,Func<object>>)typeof(Editor).GetField("read",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(edit);
         foreach(var f in p.Fields){
            var val=reads[f.Name]();
            if(!f.Multiple && !Equals(val,f.Read(r)))throw new Exception("value mismatch "+f.Name+" "+val+" expected "+f.Read(r));
         }
         blank.Close();edit.Close();
        }
        w.Open(p);w.UpdateLayout();
        if(w.current.Page!=p || w.Rows.Items.Count==0 || w.Selected==null)throw new Exception("grid "+p.Type.Name);
        if(p.Type==typeof(ProductionOrder)){
         var text=w.Rows.Columns[0].GetCellContent(w.Rows.Items[0]) as TextBlock;
         Check(text!=null && text.Text==((ProductionOrder)w.Selected).OrderNo,"Grid binding");
         w.Search.Text="ПР-003";Check(w.Rows.Items.Count==1,"Search");
        }
     }
     var user=Catalog.For(typeof(User));var target=(User)new Register(u,user).Items.Values.Cast<User>().Single(x=>x.LoginName=="kotova");
     var v=Values(user,target);v["IsEnabled"]=true; Store.Save(u,user,target,v,pwd);
     var a=Store.Login("kotova",pwd,false);Check(Store.Rights(a)=="W","Warehouse role");
     var po=Catalog.For(typeof(ProductionOrder));
     Fail(()=>Store.Save(a,po,null,null),"Denied");
     var prod=(ProductionOrder)new Register(u,po).Items.Values.First();
     v=Values(po,prod);v["OrderNo"]="TEST-01";v["Status"]="Запланирован";Store.Save(u,po,null,v);
     prod=new Register(u,po).Items.Values.Cast<ProductionOrder>().Single(o=>o.OrderNo=="TEST-01");
     v["Status"]="Отгружен";Fail(()=>Store.Save(u,po,prod,v),"Reject skip");
     v["Status"]="В работе";Store.Save(u,po,prod,v);
     Fail(()=>Store.Save(u,po,prod,v),"Stale edit");
     var receipt=Catalog.For(typeof(PurchaseReceipt));
     var old=new Register(a,receipt).Items.Values.Cast<PurchaseReceipt>().Single(o=>o.LineID==4);
     var rvalues=Values(receipt,old);rvalues["GoodQty"]=10m;Store.Save(a,receipt,null,rvalues);
     using(var db=Store.Open())Check(db.StockBalance.Find(1,3).Quantity==69m && db.StockBalance.Find(3,3).Quantity==2m,"Stock");
     rvalues["GoodQty"]=100m;
     bool blocked=false;try{Store.Save(a,receipt,null,rvalues);}catch(Exception){blocked=true;} Check(blocked,"Overdelivery");
     var newer=new Register(a,receipt).Items.Values.Cast<PurchaseReceipt>().First(o=>o.LineID==4);
     Store.Save(a,receipt,newer,null,delete:true);
     using(var db=Store.Open())Check(db.StockBalance.Find(1,3).Quantity==59m,"Delete receipt");
     var sales=Catalog.For(typeof(PurchaseOrder));
     var sale=(PurchaseOrder)new Register(u,sales).Items.Values.First();
     v=Values(sales,sale); v["OrderNo"]="CHECK";v["SupplierID"]=1;
     Store.Save(u,sales,null,v);
     var purchase=new Register(u,sales).Items.Values.Cast<PurchaseOrder>().Single(o=>o.OrderNo=="CHECK");
     var lines=Catalog.For(typeof(PurchaseOrderLine));
     v=Values(lines,new PurchaseOrderLine{PurchaseOrderID=purchase.PurchaseOrderID,MaterialID=1,OrderedQty=5,UnitPrice=15});
     Fail(()=>Store.Save(u,lines,null,v),"Min batch");
     v["OrderedQty"]=50m;
     Store.Save(u,lines,null,v);
     var pur=new Register(u,sales);
     Check(pur.Items.Any(t=>((PurchaseOrder)t.Value).OrderNo=="CHECK" && (decimal)t.Key["Total"]==750m),"Purchase amount");
     var staff=Catalog.For(typeof(Employee));
     var person=new Register(u,staff).Items.Values.Cast<Employee>().Single(o=>o.EmployeeID==2);
     v=Values(staff,person);v["Qualification"]=new[]{1,2};
     Store.Save(u,staff,person,v);
     using(var db=Store.Open())Check(db.Employee.Include(x=>x.Qualification).Single(o=>o.EmployeeID==2).Qualification.Count==2,"Qualifications");
     var newacc=new User{LoginName="check",EmployeeID=2,IsEnabled=true};
     v=Values(user,newacc);v["Role"]=new[]{2,6};
     Store.Save(u,user,null,v,pwd);
     Check(Store.Rights(Store.Login("check",pwd,false))=="MO","New user roles");
     Say("PASS");
    }catch(Exception e){Say(e.ToString());}
    Environment.Exit(0);
   }
 }
}