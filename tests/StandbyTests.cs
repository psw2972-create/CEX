using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.Serialization;

internal static class StandbyTests {
 [STAThread] public static void Main(string[] args){
  if(args.Length==4 && args[0]=="--live"){
   string folder=args[3];
   File.WriteAllText(Path.Combine(folder,"heartbeat.txt"),"ready");
   for(int n=0;n<500;n++){
    if(File.Exists(Path.Combine(folder,"stop.txt"))){
     string staged=Path.Combine(folder,"final-test.json");
     if(File.Exists(staged))File.Copy(staged,Path.Combine(folder,"live.json"),true);
     return;
    }
    Thread.Sleep(20);
   }
   Environment.Exit(2);
  }
  CEX.CheckStandby();
 }
}
public partial class CEX {
 static int standbyChecks;
 static void ExpectIdle(bool ok,string reason){
  if(!ok)throw new Exception(reason);
  standbyChecks++;
 }
 static string TestSession(string root,string name,DateTime stamp){
  string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);
  string path=Path.Combine(dir,"events.csv");
  File.WriteAllText(path,"row");File.SetLastWriteTimeUtc(path,stamp);
  path=Path.Combine(dir,"target.txt");
  File.WriteAllText(path,"0");File.SetLastWriteTimeUtc(path,stamp);
  Directory.SetLastWriteTimeUtc(dir,stamp);return dir;
 }
 internal static void CheckStandby(){
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.uptime=Stopwatch.StartNew();o.huntTime=new Stopwatch();
  o.prices=new Dictionary<string,long>();o.priorDrop=new DropState();
  o.StartDrop();
  o.ServiceWorker(false,0);o.ServiceWorker(false,90000);
  ExpectIdle(o.dropWorker==null&&o.dropFolder==null,"idle startup");
  ExpectIdle(!GraceExpired(-1,90000)&&!GraceExpired(1000,30999)&&GraceExpired(1000,31000),"30s deadline");
  ExpectIdle(TrayState(false,true)=="거상 실행 대기"&&TrayState(true,true)=="일시정지"&&TrayState(true,false)=="실행 중","tray");
  string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  try{
   DateTime old=DateTime.UtcNow.AddDays(-40);
   string expired=TestSession(root,Guid.NewGuid().ToString("N"),old);
   string keep=TestSession(root,Guid.NewGuid().ToString("N"),old);
   string other=TestSession(root,"personal",old);
   string recent=TestSession(root,Guid.NewGuid().ToString("N"),DateTime.UtcNow);
   string extra=TestSession(root,Guid.NewGuid().ToString("N"),old);
   string note=Path.Combine(extra,"note.txt");File.WriteAllText(note,"keep");
   File.SetLastWriteTimeUtc(note,old);Directory.SetLastWriteTimeUtc(extra,old);
   string fresh=TestSession(root,Guid.NewGuid().ToString("N"),old);
   File.SetLastWriteTimeUtc(Path.Combine(fresh,"events.csv"),DateTime.UtcNow);
   string unrelated=TestSession(root,Guid.NewGuid().ToString("N"),old);
   File.Delete(Path.Combine(unrelated,"target.txt"));Directory.SetLastWriteTimeUtc(unrelated,old);
   ExpectIdle(CleanSessions(root,keep,DateTime.UtcNow.AddDays(-30))==1,"cleanup count");
   ExpectIdle(!Directory.Exists(expired)&&Directory.Exists(keep)&&Directory.Exists(other)&&Directory.Exists(recent)&&File.Exists(note),"cleanup safety");
   ExpectIdle(Directory.Exists(fresh)&&Directory.Exists(unrelated),"protect recent activity and unrelated CSV");
   string payload="{\"total\":200,\"items\":[{\"name\":\"비영신검\",\"quantity\":2,\"subtotal\":200}],\"visible\":[]}";
   o.priorDrop=new DropState{items=new[]{new DropItem{name="비영신검",quantity=1,subtotal=100}}};
   o.dropFolder=keep;SeedWorker(keep,payload);o.ReadDrop();
   ExpectIdle(o.dropTotal==300&&o.CombinedDrop()[0].quantity==3,"prior and raw");
   File.WriteAllText(Path.Combine(keep,"live.json"),"{\"items\":[null]}");
   ExpectIdle(!o.ReadSnapshot(keep)&&o.dropTotal==300&&o.lastDropJson==payload,"malformed snapshot cannot reset totals");
   o.dropFolder=null;o.nextDropRead=0;o.ReadDrop();
   ExpectIdle(o.dropTotal==300&&o.lastDropJson==payload,"idle preserves drops");
   if(Environment.OSVersion.Platform==PlatformID.Win32NT){
    PackageRoot=root;
    File.Copy(typeof(StandbyTests).Assembly.Location,Path.Combine(root,"worker.exe"));
    o.trackedGame=new IntPtr(22);
    o.ServiceWorker(true,100000);
    ExpectIdle(o.dropWorker!=null,"launch on detection");
    string first=o.dropFolder;
    try{
     ExpectIdle(SpinWait.SpinUntil(()=>File.Exists(Path.Combine(first,"heartbeat.txt")),5000),"worker ready");
     ExpectIdle(File.ReadAllText(Path.Combine(first,"live.json"))==payload,"reseed baseline");
     ExpectIdle(File.ReadAllText(Path.Combine(first,"target.txt"))=="22","initial target");
     string target=Path.Combine(first,"target.txt");
     using(var locked=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.None)){
      o.trackedGame=new IntPtr(42);o.PublishTarget(o.trackedGame);
      ExpectIdle(o.retryTarget,"retry locked target");
     }
     o.ServiceWorker(true,100100);
     ExpectIdle(!o.retryTarget&&File.ReadAllText(target)=="42","retry publishes replacement window");
     o.ServiceWorker(false,101000);o.ServiceWorker(false,130999);
     ExpectIdle(o.dropWorker!=null&&!o.dropWorker.HasExited,"grace");
     o.ServiceWorker(true,131000);
     ExpectIdle(o.dropFolder==first,"short reconnect reuses process");
     File.WriteAllText(Path.Combine(first,"final-test.json"),payload.Replace("200","300").Replace("quantity\":2","quantity\":3"));
     o.trackedGame=IntPtr.Zero;
     o.ServiceWorker(false,132000);o.ServiceWorker(false,162000);
     ExpectIdle(o.dropWorker==null && File.Exists(Path.Combine(first,"stop.txt")),"stop on timeout");
     ExpectIdle(SpinWait.SpinUntil(()=>!o.workerStopping,5000),"graceful exit");
     o.ServiceWorker(false,230000);
     ExpectIdle(o.dropWorker==null,"watchdog suppressed");
     o.trackedGame=new IntPtr(33);
     o.ServiceWorker(true,231000);
     ExpectIdle(o.dropWorker!=null&&o.dropFolder!=first,"new process after standby");
     o.nextDropRead=0;o.ReadDrop();
     ExpectIdle(o.dropTotal==400&&o.CombinedDrop()[0].quantity==4,"preserve last drop without duplicate");
    }finally{
     string last=o.dropFolder;o.StopDrop();
     SpinWait.SpinUntil(()=>!o.workerStopping,10000);
     if(!o.workerStopping){
      if(last!=null&&last!=first)Directory.Delete(last,true);
      Directory.Delete(first,true);
     }
    }
   }
  }finally{Directory.Delete(root,true);}
  Console.WriteLine("Standby checks passed: "+standbyChecks);
 }
}
