using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.Serialization;
using System.Collections.Generic;

internal static class DropMetricTests {
 public static void Main(){CEX.CheckDropMetric();}
}

public partial class CEX {
 static int dropChecks;
 static void VerifyDrop(bool ok,string name){
  if(!ok)throw new Exception(name);
  dropChecks++;
 }
 internal static void CheckDropMetric(){
  System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.prices=new Dictionary<string,long>();
  string prefix="0,2,True,-42,57,0,";
  o.ParsePrefs(prefix+"63");
  VerifyDrop(o.displayMask==255,"pre-inn migration");
  o.ParsePrefs(prefix+"127,0123456,1");
  VerifyDrop(o.metricOrder==DefaultOrder && o.displayMask==255 && !o.showDropKinds,"existing default");
  o.ParsePrefs(prefix+"33,6543210,0");
  VerifyDrop(o.metricOrder=="65743210" && o.displayMask==161,"keep hidden items and order");
  VerifyDrop(!o.innAlerts && !o.hideInactive && o.freePosition==new Point(-42,57),"keep alerts and position");
  for(int m=1;m<=255;m++){
   string prefs=prefix+m+",70123456,0,"+(m%2);
   o.ParsePrefs(prefs);
   VerifyDrop(o.FormatPrefs()==prefs && o.showDropKinds==(m%2!=0),"round trip mask "+m);
  }
  o.ParsePrefs(prefix+"255,11111111,1,1");
  VerifyDrop(o.metricOrder==DefaultOrder,"reject duplicate positions");
  o.priorDrop=new DropState{items=new[]{new DropItem{name="A",quantity=50,subtotal=500}}};
  o.rawDrop=new DropState{items=new[]{
   new DropItem{name="A",quantity=6,subtotal=60},
   new DropItem{name="B",quantity=38,subtotal=380},
   new DropItem{name="C",quantity=24,subtotal=240},
   new DropItem{name="D",quantity=10,subtotal=100},
   new DropItem{name="excluded",quantity=40,subtotal=0}
  }};
  o.Reprice();
  VerifyDrop(o.DropText(true)=="128개 · 4종" && o.DropText(false)=="128개","merged quantity and unique types");
  VerifyDrop(o.dropTotal==1280 && o.dropState.items.Length==4,"match drop history");
  o.prices["A"]=0;
  o.Reprice();
  VerifyDrop(o.dropTotal==720 && o.DropText(true)=="128개 · 4종","price changes do not duplicate");
  o.rawDrop.items[0].quantity++;
  o.Reprice();
  VerifyDrop(o.dropTotal==720 && o.DropText(false)=="129개","quantity changes with same money");
  o.SetDrops(new DropState{items=new[]{new DropItem{quantity=12345}}});
  VerifyDrop(o.DropText(true)=="12,345개 · 1종","large count");
  using(var bitmap=new Bitmap(260,108))
  using(var g=Graphics.FromImage(bitmap)){
   foreach(bool kinds in new[]{false,true}){
    o.showDropKinds=kinds;
    foreach(int width in new[]{81,128,160,180,250}){
     g.Clear(Color.Transparent);
     o.DrawDropMetric(g,0,width);
     int white=0,green=0;
     for(int y=0;y<80;y++)for(int x=0;x<width;x++){
      Color pixel=bitmap.GetPixel(x,y);
      if(pixel.A<100)continue;
      if(pixel.R>220 && pixel.B>220)white++;
      if(pixel.G>pixel.R+40)green++;
     }
     VerifyDrop(white>0 && green>0,"white label and green quantity");
     VerifyDrop(bitmap.GetPixel(12,15).A==0 && bitmap.GetPixel(width,40).A==0,"no tile background");
    }
   }
  }
  o.SetDrops(new DropState());
  VerifyDrop(o.DropText(true)=="0개 · 0종" && o.dropTotal==0,"reset");
  Console.WriteLine("Drop metric checks passed: "+dropChecks);
 }
}
