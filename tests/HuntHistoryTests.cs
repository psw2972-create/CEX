using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Collections.Generic;

internal static class HuntHistoryTests {
 [STAThread] public static void Main(){CEX.TestHistory();}
}
public partial class CEX {
 static int historyChecks;
 static void VerifyHistory(bool ok,string why){
  if(!ok)throw new Exception(why);
  historyChecks++;
 }
 static CEX HistoryInstance(){
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.huntTime=new Stopwatch();o.missingTime=new Stopwatch();o.uptime=Stopwatch.StartNew();
  o.prices=new Dictionary<string,long>();o.priorDrop=new DropState();o.StartDrop();
  return o;
 }
 internal static void TestHistory(){
  string folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(folder);
  try{HistoryInstance().HistoryCases(folder);}
  finally{Directory.Delete(folder,true);}
  Console.WriteLine("Hunt history checks passed: "+historyChecks);
 }
 void ShutdownCases(string path,string transfer){
  var one=new IntPtr(1);var zero=IntPtr.Zero;
  var logoff=new IntPtr(unchecked((int)0x80000000));
  VerifyHistory(!ShouldClearSession(0x16,one,zero),"default retain on shutdown");
  deleteOnExit=true;
  VerifyHistory(!ShouldClearSession(0x11,one,zero),"shutdown query");
  VerifyHistory(!ShouldClearSession(0x16,zero,logoff),"cancelled logoff");
  VerifyHistory(!ShouldClearSession(0x16,one,one),"Restart Manager");
  VerifyHistory(!ShouldClearSession(0x16,one,new IntPtr(0x40000000)),"forced close");
  quitting=true;
  VerifyHistory(!ShouldClearSession(0x16,one,zero),"update in progress");
  quitting=false;
  VerifyHistory(ShouldClearSession(0x16,one,zero),"shutdown and restart");
  VerifyHistory(ShouldClearSession(0x16,one,logoff),"logoff");
  huntStarted=true;battles=7;
  VerifyHistory(SaveHistory(path)&&SaveHistory(path),"session before shutdown");
  File.Copy(path,transfer);
  ClearSession(path,transfer);
  FinishHistory();Checkpoint();
  VerifyHistory(!File.Exists(path)&&!File.Exists(path+".bak")&&!File.Exists(transfer)&&!File.Exists(path+".clear"),"close cannot recreate history");
  VerifyHistory(!ShouldClearSession(0x16,one,zero),"idempotent shutdown");
  var next=HistoryInstance();
  File.WriteAllText(path+".bak","{\"battles\":7,\"items\":[]}");
  File.Copy(path+".bak",transfer);
  File.WriteAllText(path+".clear","1");
  next.RecoverHistory(path,transfer,true);
  VerifyHistory(next.battles==0&&!File.Exists(path+".clear")&&!File.Exists(path+".bak")&&!File.Exists(transfer),"finish interrupted cleanup before restore");
  next.battles=3;next.huntStarted=true;
  VerifyHistory(next.SaveHistory(path),"new session saves normally");
  var recovered=HistoryInstance();recovered.deleteOnExit=true;
  recovered.RecoverHistory(path,transfer,false);
  VerifyHistory(recovered.battles==3,"no marker after crash preserves new session");
 }
 void HistoryCases(string folder){
  string path=Path.Combine(folder,"history.json"),transfer=Path.Combine(folder,"update-session.json");
  const string old="0,2,True,-10,20,1,255,01237456,1,1";
  ParsePrefs(old+",1");
  VerifyHistory(!deleteOnExit&&battleOnly&&!HistoryChanged(),"legacy default");
  userExit=true;VerifyHistory(!ClearOnClose(),"retain on explicit exit by default");
  foreach(bool only in new[]{false,true}){
   battleOnly=only;deleteOnExit=true;
   string pref=FormatPrefs();ParsePrefs(old);ParsePrefs(pref);
   VerifyHistory(deleteOnExit&&battleOnly==only&&ClearOnClose(),"independent opt-in");
  }
  userExit=false;quitting=true;
  VerifyHistory(!ClearOnClose(),"updater and unspecified close keep state");
  huntStarted=true;restoredTicks=120*TimeSpan.TicksPerSecond;
  combatDuration.milliseconds=40500;battles=4;measuredBattles=3;totalBattleSeconds=39;
  rawDrop=Json().Deserialize<DropState>("{\"items\":[{\"name\":\"검\",\"quantity\":1,\"subtotal\":120}],\"visible\":[[\"검\",1]]}");
  huntTime.Start();
  VerifyHistory(SaveHistory(path),"first checkpoint");
  VerifyHistory(!HistoryChanged(),"no immediate repeat");
  restoredTicks+=5*TimeSpan.TicksPerSecond;
  VerifyHistory(HistoryChanged(),"five seconds");
  var r=HistoryInstance();r.battleOnly=true;r.prices["검"]=300;r.deleteOnExit=true;
  r.RecoverHistory(path,transfer,false);
  VerifyHistory(!r.huntTime.IsRunning&&r.SessionElapsed.Ticks==savedHistory.ticks&&r.HuntElapsed.TotalMilliseconds==40500,"no offline time");
  VerifyHistory(r.battles==4&&r.AverageText()=="13초"&&r.dropTotal==300,"battle stats and custom price");
  var seed=Json().Deserialize<DropState>(r.lastDropJson);
  VerifyHistory(seed.items.Length==0&&seed.total==0&&seed.visible[0][0].ToString()=="검","worker duplicate suppression");
  SeedWorker(folder,r.lastDropJson);
  VerifyHistory(r.ReadSnapshot(folder)&&r.dropTotal==300,"seed does not double count");
  File.WriteAllText(Path.Combine(folder,"live.json"),"{\"items\":[{\"name\":\"검\",\"quantity\":1,\"subtotal\":120}]}");
  VerifyHistory(r.ReadSnapshot(folder)&&r.dropTotal==600&&r.HistoryChanged(),"new loot added once");
  r.SetManualPause(true);
  VerifyHistory(r.SaveHistory(path)&&!r.HistoryChanged(),"idle without writes");
  var h=HistoryInstance();h.RecoverHistory(path,transfer,false);
  VerifyHistory(h.paused&&h.dropTotal==240&&h.CombinedDrop()[0].quantity==2,"pause and original prices");
  File.WriteAllText(path,"{");
  h=HistoryInstance();h.RecoverHistory(path,transfer,false);
  VerifyHistory(h.dropTotal==120&&h.ReadHistory(path+".bak")!=null&&h.ReadHistory(path)!=null,"backup recovery");
  File.WriteAllText(transfer,"{\"ticks\":1200000000,\"seconds\":30,\"battles\":9,\"started\":true,\"items\":[]}");
  h=HistoryInstance();h.RecoverHistory(path,transfer,true);
  VerifyHistory(h.battles==9&&h.CaptureHistory().combatMs==30000&&!File.Exists(transfer),"legacy update handoff");
  File.Copy(path,transfer);File.Copy(path,path+".tmp");
  VerifyHistory(h.ClearHistory(path,transfer)&&!File.Exists(path+".tmp"),"manual clear");
  h=HistoryInstance();h.RecoverHistory(path,transfer,true);
  VerifyHistory(!h.HistoryChanged()&&h.battles==0&&!File.Exists(path+".bak")&&!File.Exists(transfer),"reset survives restart");
  HistoryInstance().ShutdownCases(path,transfer);
 }
}
