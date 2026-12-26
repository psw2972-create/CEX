using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Windows.Forms;

internal static class ClientCycleTests {
 [STAThread] public static void Main(){CEX.CheckClientCycle();}
}

public partial class CEX {
 static int clientChecks;
 static void ClientCheck(bool ok,string reason){
  if(!ok)throw new Exception(reason);
  clientChecks++;
 }
 internal static void CheckClientCycle(){
  var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
  GC.SuppressFinalize(o);
  o.clients=new List<ClientSlot>();
  o.positions=new Dictionary<string,SavedRect>();
  o.uptime=Stopwatch.StartNew();
  o.restoreEnabled=true;
  o.positions["6"]=new SavedRect{X=-100,Y=50,W=1024,H=768};
  o.ResetCycle();o.cycleDown=false;o.cycleRegistered=true;
  ClientCheck(o.OnCycleEdge(true,0)==CycleAction.Switch,"hotkey first");
  o.cycleDown=true;
  ClientCheck(o.OnCycleEdge(false,25)==CycleAction.Ignore && o.OnCycleEdge(true,500)==CycleAction.Ignore,"no poll duplicate or hold");
  o.cycleDown=false;
  ClientCheck(o.OnCycleEdge(false,550)==CycleAction.Wait,"poll waits for registration");
  o.cycleDown=true;
  ClientCheck(o.OnCycleEdge(true,610)==CycleAction.Switch && !o.PollDue(650),"message wins");
  o.cycleDown=false;
  ClientCheck(o.OnCycleEdge(false,800)==CycleAction.Wait && !o.PollDue(899) && o.PollDue(900) && !o.PollDue(925),"short tap fallback once");
  ClientCheck(o.OnCycleEdge(true,940)==CycleAction.Retry && o.OnCycleEdge(true,941)==CycleAction.Ignore,"late message same target only");
  ClientCheck(o.OnCycleEdge(true,1050,600)==CycleAction.Ignore,"stale message");
  ClientCheck(o.OnCycleEdge(true,1100)==CycleAction.Switch,"fresh press");
  ClientCheck(o.OnCycleEdge(false,1300)==CycleAction.Wait && !o.PollDue(1900),"stalled UI");
  o.OnCycleEdge(false,2100);o.ResetCycle();
  ClientCheck(!o.PollDue(2200),"assignment cancels pending poll");
  o.cycleRegistered=false;o.cycleDown=false;
  ClientCheck(o.OnCycleEdge(false,2300)==CycleAction.Switch,"unregistered fallback immediate");
  ClientCheck(o.OnCycleEdge(true,2450,175)==CycleAction.Retry,"queued message after release");
  var origin=new IntPtr(1);
  ClientCheck(CanRetryCycle(origin,origin,false,160),"retry unchanged");
  ClientCheck(!CanRetryCycle(origin,origin,true,400),"no second retry");
  ClientCheck(!CanRetryCycle(origin,new IntPtr(3),false,160),"respect focus change");
  ClientCheck(!CanRetryCycle(origin,origin,false,1000),"no stale retry");
  var found=new List<Tuple<DateTime,int,IntPtr>>();
  ClientCheck(o.MainActivationTarget(IntPtr.Zero)==IntPtr.Zero,"empty");
  for(int n=1;n<=6;n++){
   found.Add(Tuple.Create(DateTime.MinValue,n,new IntPtr(n)));
   o.SyncClients(found);
   ClientCheck(o.MainActivationTarget(IntPtr.Zero)==new IntPtr(1),"from desktop");
   for(int i=1;i<=n;i++)ClientCheck(o.MainActivationTarget(new IntPtr(i))==(i==1?IntPtr.Zero:new IntPtr(1)),"main only "+n);
  }
  ClientCheck(o.clients[5].restoreTarget==o.positions["6"],"slot 6 restore");
  found.Reverse();o.SyncClients(found);
  ClientCheck(o.MainActivationTarget(new IntPtr(5))==new IntPtr(1),"z order stable");
  found.RemoveAll(f=>f.Item2==3);o.SyncClients(found);
  ClientCheck(o.MainActivationTarget(new IntPtr(2))==new IntPtr(1),"auxiliary closed");
  found.Add(Tuple.Create(DateTime.MinValue,2,new IntPtr(7)));o.SyncClients(found);
  ClientCheck(o.SlotOf(new IntPtr(7))==3,"reuse auxiliary slot");
  found.Add(Tuple.Create(DateTime.MinValue,9,new IntPtr(9)));o.SyncClients(found);
  ClientCheck(o.clients.Count==6 && o.MainActivationTarget(new IntPtr(6))==new IntPtr(1),"six slots");
  found.RemoveAll(f=>f.Item2==1||f.Item2==9);o.SyncClients(found);
  ClientCheck(o.MainActivationTarget(new IntPtr(2))==IntPtr.Zero,"no fallback to auxiliary");
  ClientCheck(o.MainActivationTarget(IntPtr.Zero)==IntPtr.Zero,"desktop without main");
  found.Add(Tuple.Create(DateTime.MinValue,10,new IntPtr(10)));o.SyncClients(found);
  ClientCheck(o.MainActivationTarget(new IntPtr(2))==new IntPtr(10),"new main slot");
  if(Environment.OSVersion.Platform==PlatformID.Win32NT){
   var forms=new List<Form>();
   try{
    for(int i=0;i<6;i++){
     var f=new Form{Text="Gersang",ShowInTaskbar=i%2==0};
     forms.Add(f);f.Show();
    }
    forms[3].WindowState=FormWindowState.Minimized;
    var dialog=new Form{Text="Gersang"};
    dialog.Show(forms[0]);
    var actual=ClientWindows();
    ClientCheck(actual!=null && !actual.Exists(t=>t.Item3==dialog.Handle),"exclude owned dialog");
    dialog.Dispose();
    ClientCheck(actual!=null && forms.TrueForAll(f=>actual.Exists(t=>t.Item3==f.Handle)),"six real windows in one process");
    o.SyncClients(actual);
    ClientCheck(o.clients.Count==6,"six enumerated");
    var seen=new HashSet<IntPtr>();
    foreach(var c in o.clients){
     ClientCheck(seen.Add(c.h),"distinct handles");
     ClientCheck(o.MainActivationTarget(c.h)==(c.slot==1?IntPtr.Zero:o.MainClientHandle()),"only main");
    }
    ClientCheck(o.ValidClient(o.MainClientHandle()),"valid main");
    ClientCheck(!o.ValidClient(o.clients[1].h),"reject auxiliary");
   }finally{foreach(var f in forms)f.Dispose();}
  }
  Console.WriteLine("Client cycle checks passed: "+clientChecks);
 }
}
