using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;

internal static class CombatDurationTests {
 [STAThread] public static void Main(){CEX.TestCombatDuration();}
}
public partial class CEX {
 static int timeChecks;
 static void CheckTime(bool ok,string reason){
  if(!ok)throw new Exception(reason);
  timeChecks++;
 }
 internal static void TestCombatDuration(){
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.huntTime=new Stopwatch();o.missingTime=new Stopwatch();o.uptime=Stopwatch.StartNew();
  o.TestTimeModes();
  Console.WriteLine("Combat duration checks passed: "+timeChecks);
 }
 void TestTimeModes(){
  const string prefs="0,2,True,-10,20,1,255,01237456,1,1";
  ParsePrefs(prefs);
  CheckTime(!battleOnly && FormatPrefs()==prefs,"default off, old prefs");
  ParsePrefs(prefs+",1");
  CheckTime(battleOnly && showDropKinds && FormatPrefs()==prefs+",1","remember choice");
  ParsePrefs(prefs);
  CheckTime(!battleOnly,"legacy off");
  var c=new CombatDuration();
  c.Sample(0,true,false,false);
  c.Sample(100,false,false,true);
  CheckTime(c.milliseconds==0,"single hit");
  c.Sample(500,true,false,false);
  c.Sample(600,true,false,false);
  for(int t=700;t<10500;t+=100)c.Sample(t,true,true,false);
  c.Sample(10500,true,true,true);
  c.Sample(10700,true,true,true);
  c.Sample(25000,false,false,true);
  CheckTime(c.milliseconds==10000,"result, duplicate and field");
  for(int t=30000;t<35000;t+=100)c.Sample(t,true,true,false);
  c.Sample(35000,false,false,true);
  CheckTime(c.milliseconds==15000,"missed result then field");
  c.Sample(35100,true,true,false);
  c.Sample(35200,false,false,false);
  c.Sample(35400,true,true,false);
  CheckTime(c.milliseconds==15300,"short OCR miss");
  c.Sample(36000,false,false,false);
  c.Sample(60000,true,true,false);
  CheckTime(c.milliseconds==15300,"no capture gap");
  c.Stop();c.Sample(60500,true,true,false);
  CheckTime(c.milliseconds==15300,"no paused time");
  dropTotal=1200;
  var legacy=Json().Deserialize<UpdateState>("{\"ticks\":1200000000,\"seconds\":40.5}");
  RestoreClocks(legacy);
  CheckTime(HuntText()=="00:02:00","normal display");
  SelectBattleTime(true);
  CheckTime(HuntElapsed.TotalSeconds==40.5 && hourly==106666,"legacy battle seconds, new rate");
  SelectBattleTime(false);
  CheckTime(HuntElapsed.TotalSeconds==120 && hourly==36000,"restore original rate");
  SelectBattleTime(true);
  string saved=Json().Serialize(new UpdateState{ticks=SessionElapsed.Ticks,combatMs=combatDuration.milliseconds,seconds=10});
  ResetClocks();
  SelectBattleTime(true);
  CheckTime(hourlyMinute==0 && hourly==0 && HuntElapsed.Ticks==0 && SessionElapsed.Ticks==0,"reset");
  RestoreClocks(Json().Deserialize<UpdateState>(saved));
  CheckTime(SessionElapsed.TotalSeconds==120 && HuntElapsed.TotalSeconds==40.5,"two clocks restored");
  ResetClocks();
  dropFolder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(dropFolder);
  try{
   string signal=Path.Combine(dropFolder,"pause.txt");
   InterruptCount();
   CheckTime(ShowPausedTime(),"yellow before first battle");
   ObserveBattleClock(false,true,false);ObserveGauge(true);
   for(int i=0;i<3;i++)ObserveCombatFrame(true,false);
   CheckTime(huntTime.IsRunning && pendingBattle,"start combat");
   CheckTime(!ShowPausedTime(),"normal color in combat");
   ObserveCombatFrame(true,true);
   CheckTime(ShowPausedTime(),"yellow immediately on result");
   ObserveBattleClock(false,true,false);ObserveGauge(true);
   CheckTime(huntTime.IsRunning && !MeasurementPaused() && File.ReadAllText(signal)=="0","field permits delayed drops");
   CheckTime(ShowPausedTime(),"yellow on field while drops enabled");
   SelectBattleTime(false);
   CheckTime(!ShowPausedTime(),"normal mode stays normal on field");
   SelectBattleTime(true);
   CheckTime(ShowPausedTime(),"switching back restores yellow");
   TimeSpan stopped=HuntElapsed;
   for(int i=0;i<10;i++){ObserveBattleClock(false,true,false);ObserveGauge(true);}
   CheckTime(HuntElapsed==stopped,"no field time");
   ToggleMeasurement();
   CheckTime(ShowPausedTime(),"yellow on manual pause");
   CheckTime(File.ReadAllText(signal)=="1" && HuntElapsed==stopped,"manual pause");
   ObserveCombatFrame(true,false);ObserveCombatFrame(true,false);
   CheckTime(huntTime.IsRunning && File.ReadAllText(signal)=="0","resume");
   CheckTime(!ShowPausedTime(),"normal color on resume");
   CaptureGapForTest();
   InterruptCount();
   CheckTime(!huntTime.IsRunning && File.ReadAllText(signal)=="1","client lost");
  }finally{Directory.Delete(dropFolder,true);}
 }
 void CaptureGapForTest(){
  combatDuration.Stop();
  combatDuration.Sample(100,true,true,false);
  combatDuration.Sample(300,true,true,false);
  TimeSpan before=HuntElapsed;
  PauseHunt();
  combatDuration.Sample(600,true,true,false);
  CheckTime(before==HuntElapsed,"pause splits clock intervals");
 }
}
