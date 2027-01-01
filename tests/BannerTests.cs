using System;
using System.IO;
using System.Drawing;
using System.Runtime.Serialization;
using System.Windows.Forms;
internal static class BannerTests {
 [STAThread] public static void Main(){CEX.TestBanners();}
}
public partial class CEX {
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
 static int bannerChecks;
 static void ExpectBanner(bool ok,string reason){
  if(!ok)throw new Exception(reason);
  bannerChecks++;
 }
 internal static void TestBanners(){
  const string old="0,2,True,-10,20,1,255,01237456,1,1,1,1";
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.ParsePrefs(old);
  ExpectBanner(!o.advanceEnabled&&!o.muteAlerts&&o.advanceHours==1&&o.FormatPrefs()==old,"default and legacy");
  o.ParsePrefs(old+",1,2,0");
  ExpectBanner(o.advanceEnabled&&o.advanceHours==2&&o.muteAlerts&&o.deleteOnExit&&o.battleOnly,"all flags");
  ExpectBanner(o.FormatPrefs()==old+",1,2,0","round trip");
  o.ParsePrefs(old+",1,100,1");
  ExpectBanner(o.advanceHours==1&&!o.muteAlerts,"invalid hours");
  ExpectBanner(o.alertVolume==60,"legacy volume");
  for(int level=0;level<=100;level++){
   o.ParsePrefs(old+",1,2,0,"+level);
   o.ParsePrefs(o.FormatPrefs());
   ExpectBanner(o.alertVolume==level&&o.muteAlerts&&o.advanceHours==2&&o.deleteOnExit&&o.battleOnly,"volume round trip "+level);
   ExpectBanner(VolumeFromX(60+level*4)==level,"slider "+level);
  }
  o.ParsePrefs(old+",1,2,1,101");
  ExpectBanner(o.alertVolume==60&&!o.muteAlerts,"bad volume fallback");
  ExpectBanner(VolumeFromX(-3)==0&&VolumeFromX(625)==100&&AlertWave(0)==null,"limits and mute");
  ExpectBanner(!DistinctKeys(Keys.F4,Keys.F4)&&DistinctKeys(Keys.F4,Keys.Oemtilde),"duplicate shortcut");
  ExpectBanner(Homepage=="https://cuckoo-patch.mattetiger8192.chatgpt.site/","homepage");
  var b=new BannerClock();
  foreach(AlertKind k in new[]{AlertKind.Update,AlertKind.Weekly,AlertKind.Complete,AlertKind.Advance}){
   b.Start(k,0);
   int n=k==AlertKind.Update?5000:10000;
   ExpectBanner(b.Busy&&b.Duration==n&&b.Seconds==n/1000,"duration "+k);
   b.Step(999,true);ExpectBanner(b.Seconds==n/1000,"round up");
   b.Step(1000,true);ExpectBanner(b.Seconds==n/1000-1,"tick");b.Step(1500,false);b.Step(99000,true);
   ExpectBanner(b.Left==n-1000,"pause on hide "+k);
   for(int i=1;i<n/1000;i++)b.Step(99000+i*1000,true);
   ExpectBanner(!b.Busy&&b.Seconds==0,"expiry "+k);
  }
  var work=new Rectangle(0,0,1920,1040);
  var normal=AlertBounds(new Rectangle(0,0,1024,108),work);
  ExpectBanner(normal.Y>108&&Math.Abs(normal.Width-465)<=1&&normal.X==279,"layout");
  foreach(int width in new[]{664,800,1024,1280,1440,1920,2560}){
   var rect=AlertBounds(new Rectangle(0,0,width,108),new Rectangle(0,0,2560,1440));
   ExpectBanner(Math.Abs(rect.Height-rect.Width*144.0/1260)<=.51,"reference aspect "+width);
  }
  var above=AlertBounds(new Rectangle(0,930,1024,108),work);
  ExpectBanner(above.Bottom<930&&work.Contains(above),"bottom edge");
  var wav=CuckooChime.Wave();
  ExpectBanner(wav.Length==345644&&System.Text.Encoding.ASCII.GetString(wav,8,4)=="WAVE","embedded cue");
  var normalWave=AlertWave(60);var quiet=AlertWave(30);var loud=AlertWave(100);
  bool exact=true,scaled=true;
  for(int i=0;i<wav.Length;i++)if(normalWave[i]!=wav[i]||(i<44&&(quiet[i]!=wav[i]||loud[i]!=wav[i])))exact=false;
  for(int i=44;i<wav.Length;i+=2){
   int sample=BitConverter.ToInt16(wav,i);
   if(BitConverter.ToInt16(quiet,i)!=sample/2||BitConverter.ToInt16(loud,i)!=sample*100/60)scaled=false;
  }
  ExpectBanner(exact&&scaled,"original at 60, correct gain, no clipping");
  using(var player=new System.Media.SoundPlayer(new MemoryStream(wav))){
   player.Load();ExpectBanner(player.IsLoadCompleted,"sound loads");
  }
  if(Environment.OSVersion.Platform==PlatformID.Win32NT){
   using(var w=new AlertWindow()){
    ExpectBanner(w.Opacity==1.0,"opaque banner");
    uint key,flags;byte alpha;
    ExpectBanner(GetLayeredWindowAttributes(w.Handle,out key,out alpha,out flags) && alpha==255 && flags==2,"native full opacity");
    ExpectBanner((GetWindowLong(w.Handle,-20)&0x20)!=0,"click through");
    w.Place(normal);w.Progress=.55f;w.Seconds=6;
    foreach(AlertKind k in new[]{AlertKind.Update,AlertKind.Weekly,AlertKind.Complete,AlertKind.Advance}){
     w.Kind=k;w.Caption=k==AlertKind.Advance?"주막 임무 완료까지 02:10:30!":"자동 업데이트 완료!";
     using(var image=new Bitmap(w.Width,w.Height)){
      w.DrawToBitmap(image,w.ClientRectangle);
      Color panel=image.GetPixel(100,5);
      Color bottom=image.GetPixel(100,w.Height-4);
      ExpectBanner(panel.R<80&&panel.G<80&&panel.B<80,"dark panel");
      ExpectBanner(panel.G>bottom.G+15,"vertical gradient");
      Color pixel=image.GetPixel(110,w.Height-w.Height/6-2);
      ExpectBanner(pixel.ToArgb()!=image.GetPixel(420,w.Height-w.Height/6-2).ToArgb(),"progress");
      ExpectBanner(k==AlertKind.Update?pixel.B>pixel.R:k==AlertKind.Weekly?pixel.R>pixel.B:pixel.G>pixel.R,"paint "+k);
     }
    }
   }
  }
  Console.WriteLine("Banner checks passed: "+bannerChecks);
 }
}
