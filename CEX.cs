using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
public partial class CEX : Form {
 public static string PackageRoot;
 static void MigrateSettings(){try{string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);string dest=Path.Combine(root,"CUCKOO");Directory.CreateDirectory(dest);foreach(string name in new[]{"opacity.txt","position.txt","theme.txt","settings_pos.txt","ui.txt","custom_prices.json","hotkey.txt"}){string old=Path.Combine(root,"CEX-Beta",name),target=Path.Combine(dest,name);if(File.Exists(old)&&!File.Exists(target))File.Copy(old,target);}}catch(Exception e){Log(e.Message);}}
 static void PreparePackage(){
  var asm=System.Reflection.Assembly.GetExecutingAssembly();
  string baseDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CUCKOO","Packages");
  Directory.CreateDirectory(baseDir);
  string hash;
  using(var st=asm.GetManifestResourceStream("CEX.payload.zip"))
  using(var sha=System.Security.Cryptography.SHA256.Create()){hash=BitConverter.ToString(sha.ComputeHash(st)).Replace("-","").ToLowerInvariant();}
  PackageRoot=Path.Combine(baseDir,"v0.6.21-"+hash);
  Log("Package initialization: "+PackageRoot);
  Directory.CreateDirectory(PackageRoot);
  using(var st=asm.GetManifestResourceStream("CEX.payload.zip"))
  using(var zip=new System.IO.Compression.ZipArchive(st,System.IO.Compression.ZipArchiveMode.Read)){
   foreach(var entry in zip.Entries){
    if(String.IsNullOrEmpty(entry.Name))continue;
    string dest=Path.GetFullPath(Path.Combine(PackageRoot,entry.FullName));
    if(!dest.StartsWith(PackageRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid package path");
    if(File.Exists(dest)&&new FileInfo(dest).Length==entry.Length)continue;
    Directory.CreateDirectory(Path.GetDirectoryName(dest));
    string tmp=dest+".tmp";
    using(var input=entry.Open())using(var output=File.Create(tmp))input.CopyTo(output);
    if(File.Exists(dest))File.Delete(dest);
    File.Move(tmp,dest);
   }
  }
  foreach(string required in new[]{"worker.exe","hanja_v3.onnx","rec.onnx","dict.txt","catalog.json","CEX_DB_Final_v1.0.zip"})if(!File.Exists(Path.Combine(PackageRoot,required)))throw new IOException("Missing package file: "+required);
  Log("Package ready: "+PackageRoot);
 }


 Process dropWorker; string dropFolder; long dropTotal; long nextDropRead; string lastDropJson; long hourly, hourlyMinute;
 public class DropItem {public string name{get;set;} public int quantity{get;set;} public long subtotal{get;set;}}
 public class DropState {public object[][] visible{get;set;}public long total{get;set;} public DropItem[] items{get;set;}}
 DropState dropState=new DropState(), rawDrop=new DropState();
 bool paused=false; Keys hotkey=Keys.F4; bool assigning=false;
 System.Collections.Generic.Dictionary<string,long> prices=new System.Collections.Generic.Dictionary<string,long>(), catalog=new System.Collections.Generic.Dictionary<string,long>();
 string DataFile(string n){return Path.Combine(Path.GetDirectoryName(OpacityPath()),n);}
 System.Web.Script.Serialization.JavaScriptSerializer Json(){return new System.Web.Script.Serialization.JavaScriptSerializer(){MaxJsonLength=8000000};}
 void LoadExtra(){try{catalog=Json().Deserialize<System.Collections.Generic.Dictionary<string,long>>(File.ReadAllText(Path.Combine(PackageRoot,"catalog.json")));}catch(Exception e){Log(e.Message);}foreach(string relic in new[]{"미확인 유물(고려)(거래불가)","미확인 유물(광려산)(거래불가)","천계의 미확인 유물(거래불가)","천계의 미확인 유물(火)(거래불가)","천계의 미확인 유물(水)(거래불가)","천계의 미확인 유물(風)(거래불가)","천계의 미확인 유물(雷)(거래불가)"})catalog[relic]=2000000;try{prices=Json().Deserialize<System.Collections.Generic.Dictionary<string,long>>(File.ReadAllText(DataFile("custom_prices.json")));}catch(Exception e){Log("Price load: "+e.Message);}try{if(prices==null)prices=new System.Collections.Generic.Dictionary<string,long>();if(!File.Exists(DataFile("prices_v615.txt"))){foreach(var n in catalog.Keys){int i=n.LastIndexOf('(');long v;if(i>0&&!prices.ContainsKey(n)&&prices.TryGetValue(n.Substring(0,i),out v))prices[n]=v;}SavePrices();File.WriteAllText(DataFile("prices_v615.txt"),"1");}}catch(Exception e){Log(e.Message);}try{hotkey=(Keys)int.Parse(File.ReadAllText(DataFile("hotkey.txt")));}catch{} LoadMulti();try{if(!File.Exists(DataFile("hotkey_v613.txt"))){if(hotkey==Keys.F5&&cycleKey!=Keys.F4){hotkey=Keys.F4;File.WriteAllText(DataFile("hotkey.txt"),((int)hotkey).ToString());}File.WriteAllText(DataFile("hotkey_v613.txt"),"1");}}catch(Exception e){Log(e.Message);}}
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
 bool positionsDirty=false;
 bool cycleEnabled=true,restoreEnabled=true,pauseDown=true,cycleDown=true;
 Keys cycleKey=Keys.Oemtilde;
 class ClientSlot {public IntPtr h;public int pid;public int slot;public long restoreUntil;public SavedRect restoreTarget;public bool restoreFailed,restoreLogged;}
 public class SavedRect {public int X{get;set;} public int Y{get;set;} public int W{get;set;} public int H{get;set;}}
 System.Collections.Generic.List<ClientSlot> clients=new System.Collections.Generic.List<ClientSlot>();
 System.Collections.Generic.Dictionary<string,SavedRect> positions=new System.Collections.Generic.Dictionary<string,SavedRect>();
 public class MultiPrefs {public bool Cycle{get;set;} public bool Restore{get;set;} public int Key{get;set;}}
 void LoadMulti(){try{var v=Json().Deserialize<MultiPrefs>(File.ReadAllText(DataFile("multi.json")));cycleEnabled=v.Cycle;restoreEnabled=v.Restore;cycleKey=(Keys)v.Key;}catch{}try{positions=Json().Deserialize<System.Collections.Generic.Dictionary<string,SavedRect>>(File.ReadAllText(DataFile("client_positions.json")));}catch(Exception e){Log("Position load: "+e.Message);}if(positions==null)positions=new System.Collections.Generic.Dictionary<string,SavedRect>();if(cycleKey==hotkey)cycleEnabled=false;}
 void SaveMulti(){try{File.WriteAllText(DataFile("multi.json"),Json().Serialize(new MultiPrefs{Cycle=cycleEnabled,Restore=restoreEnabled,Key=(int)cycleKey}));}catch(Exception e){Log(e.Message);}}
 bool Down(int k){return (GetAsyncKeyState(k)&0x8000)!=0;}
 bool ShortcutPressed(Keys k){return Down((int)(k&Keys.KeyCode))&&Down(17)==((k&Keys.Control)!=0)&&Down(18)==((k&Keys.Alt)!=0)&&Down(16)==((k&Keys.Shift)!=0);}
 [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 bool cycleRegistered,pauseRegistered; Keys registeredKey,registeredPauseKey; bool registeredEnabled;
 void SyncPauseKey(){if(assigning||registeredPauseKey==hotkey)return;if(pauseRegistered)UnregisterHotKey(Handle,902);pauseRegistered=false;registeredPauseKey=hotkey;uint mods=0x4000;if((hotkey&Keys.Alt)!=0)mods|=1;if((hotkey&Keys.Control)!=0)mods|=2;if((hotkey&Keys.Shift)!=0)mods|=4;pauseRegistered=RegisterHotKey(Handle,902,mods,(uint)(hotkey&Keys.KeyCode));int error=pauseRegistered?0:Marshal.GetLastWin32Error();Log("Pause hotkey registered: "+pauseRegistered+" key="+hotkey+" error="+error);}
 void SyncCycleKey(){if(assigning)return;if(registeredKey==cycleKey&&registeredEnabled==cycleEnabled)return;if(cycleRegistered)UnregisterHotKey(Handle,901);cycleRegistered=false;registeredKey=cycleKey;registeredEnabled=cycleEnabled;if(cycleEnabled&&cycleKey!=hotkey){uint mods=0x4000;if((cycleKey&Keys.Alt)!=0)mods|=1;if((cycleKey&Keys.Control)!=0)mods|=2;if((cycleKey&Keys.Shift)!=0)mods|=4;cycleRegistered=RegisterHotKey(Handle,901,mods,(uint)(cycleKey&Keys.KeyCode));Log("Main hotkey registered: "+cycleRegistered+" key="+cycleKey);}}
 enum CycleAction { Ignore, Wait, Switch, Retry }
 long pollAt=-1,lastCycleAt=-1000;
 IntPtr pollOrigin;
 bool lastWasPoll;
 void ResetCycle(){
  pollAt=-1;lastCycleAt=-1000;lastWasPoll=false;
  cycleTarget=IntPtr.Zero;cycleDown=true;
 }
 CycleAction OnCycleEdge(bool message,long now,long age=0){
  if(message && age>500)return CycleAction.Ignore;
  if(message && pollAt>=0){
   pollAt=-1;
  }else if(message && lastWasPoll && now-lastCycleAt<=500 && (cycleDown||now-lastCycleAt<85||age>=now-lastCycleAt)){
   lastWasPoll=false;
   return CycleAction.Retry;
  }else{
   if(cycleDown||now-lastCycleAt<85||pollAt>=0)return CycleAction.Ignore;
   if(!message && cycleRegistered){
    pollAt=now;
    return CycleAction.Wait;
   }
  }
  lastWasPoll=!message;lastCycleAt=now;
  return CycleAction.Switch;
 }
 bool PollDue(long now){
  if(pollAt<0||now-pollAt<100)return false;
  bool timely=now-pollAt<=500;
  pollAt=-1;
  if(timely){lastWasPoll=true;lastCycleAt=now;}
  return timely;
 }
 bool CanCycle(){return !assigning&&cycleEnabled&&cycleKey!=hotkey;}
 void CycleInput(bool message){
  if(!CanCycle() || (message&&!cycleRegistered))return;
  long now=uptime.ElapsedMilliseconds,waiting=pollAt;
  long age=message?unchecked((uint)(Environment.TickCount-GetMessageTime())):0;
  CycleAction action=OnCycleEdge(message,now,age);
  if(message && action!=CycleAction.Ignore)cycleDown=true;
  try{
   if(action==CycleAction.Wait){cycleTarget=IntPtr.Zero;pollOrigin=GetForegroundWindow();return;}
   if(action==CycleAction.Ignore){
    if(message)Log("Main activation hotkey ignored atMs="+now+" lastMs="+lastCycleAt);
    return;
   }
   if(action==CycleAction.Retry){
    int pid;
    if(cycleTarget!=IntPtr.Zero && GetForegroundWindow()==cycleOrigin &&
       IsWindowVisible(cycleTarget) && GetWindowThreadProcessId(cycleTarget,out pid)!=0 && pid==cyclePid && SlotOf(cycleTarget)==1){
     cycleRetried=true;cycleCheckAt=now+150;
     bool ok=ActivateClient(cycleTarget);
     Log("Main activation late hotkey #"+cycleId+" delayMs="+(now-lastCycleAt)+" accepted="+ok);
    }else Log("Main activation late hotkey skipped #"+cycleId+" delayMs="+(now-lastCycleAt));
    return;
   }
   if(waiting>=0 && (now-waiting>500||GetForegroundWindow()!=pollOrigin)){
    Log("Main activation hotkey cancelled: stale or focus changed");return;
   }
   ActivateMainClient(message?"hotkey":"poll",waiting<0?0:now-waiting);
  }catch(Exception ex){Log("Main activation error: "+ex.Message);}
 }
 void PollCycle(bool pressed){
  if(!CanCycle()){ResetCycle();return;}
  long now=uptime.ElapsedMilliseconds,waiting=pollAt;
  if(PollDue(now)){
   if(GetForegroundWindow()==pollOrigin)ActivateMainClient("poll",now-waiting);
   else{lastWasPoll=false;Log("Main activation poll cancelled: focus changed");}
  }
  if(pressed&&!cycleDown)CycleInput(false);
  cycleDown=pressed;
  VerifyCycle();
 }
 void PollKeys(){
  SyncPauseKey();SyncCycleKey();
  bool p=ShortcutPressed(hotkey),c=ShortcutPressed(cycleKey);
  if(!assigning && p&&!pauseDown)TogglePause();
  pauseDown=p;PollCycle(c);
 }
 void AssignKey(){AssignKey(false);}
 void AssignKey(bool cycle){if(assigning)return;assigning=true;ResetCycle();if(pauseRegistered){UnregisterHotKey(Handle,902);pauseRegistered=false;}if(cycleRegistered){UnregisterHotKey(Handle,901);cycleRegistered=false;}try{using(var d=new KeyDialog(this,cycle)){if(d.ShowDialog()==DialogResult.OK){if(d.chosen==(cycle?hotkey:cycleKey)){MessageBox.Show("다른 기능과 중복된 단축키입니다.");return;}if(cycle){cycleKey=d.chosen;SaveMulti();}else{hotkey=d.chosen;File.WriteAllText(DataFile("hotkey.txt"),((int)hotkey).ToString());}}}}catch(Exception e){Log(e.Message);}finally{pauseDown=cycleDown=true;assigning=false;registeredKey=registeredPauseKey=Keys.None;if(opacitySettings!=null)opacitySettings.Invalidate();}}
 [DllImport("user32.dll")] static extern int GetMessageTime();
 const int MaxClients=6;
 delegate bool ClientWindowCallback(IntPtr h,IntPtr data);
 [DllImport("user32.dll")] static extern bool EnumWindows(ClientWindowCallback callback,IntPtr data);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder title,int count);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
 // Use window identity, not one Process.MainWindowHandle per process.
 static System.Collections.Generic.List<Tuple<DateTime,int,IntPtr>> ClientWindows(){
  var found=new System.Collections.Generic.List<Tuple<DateTime,int,IntPtr>>();
  var title=new System.Text.StringBuilder(128);
  bool ok=EnumWindows(delegate(IntPtr h,IntPtr data){
   if(!IsWindowVisible(h))return true;
   // A hidden taskbar owner is not a game dialog. Exclude visible owners.
   IntPtr owner=GetWindow(h,4); // GW_OWNER
   if(owner!=IntPtr.Zero && IsWindowVisible(owner))return true;
   if(GetWindowText(h,title,title.Capacity)==0||!title.ToString().Trim().Equals("Gersang",StringComparison.OrdinalIgnoreCase))return true;
   int pid;
   if(GetWindowThreadProcessId(h,out pid)==0||pid<=0)return true;
   DateTime started=DateTime.MaxValue;
   try{using(var process=Process.GetProcessById(pid))started=process.StartTime;}
   catch(ArgumentException){return true;}
   catch(System.ComponentModel.Win32Exception){}
   catch(InvalidOperationException){return true;}
   found.Add(Tuple.Create(started,pid,h));
   return true;
  },IntPtr.Zero);
  if(!ok)return null;
  found.Sort((a,b)=>{
   int order=a.Item1.CompareTo(b.Item1);
   if(order==0)order=a.Item2.CompareTo(b.Item2);
   return order!=0?order:a.Item3.ToInt64().CompareTo(b.Item3.ToInt64());
  });
  return found;
 }
 void SyncClients(System.Collections.Generic.List<Tuple<DateTime,int,IntPtr>> found){
  if(found==null)return;
  clients.RemoveAll(c=>!found.Exists(f=>c.pid==f.Item2 && c.h==f.Item3));
  foreach(var f in found){
   if(clients.Count>=MaxClients)break;
   if(clients.Exists(v=>v.h==f.Item3))continue;
   int slot=1;
   while(clients.Exists(v=>v.slot==slot))slot++;
   var c=new ClientSlot{h=f.Item3,pid=f.Item2,slot=slot};
   clients.Add(c);
   QueueRestore(c);
  }
  clients.Sort((a,b)=>a.slot.CompareTo(b.slot));
 }
 // Use the same slot as capture. A missing main slot never promotes an auxiliary client.
 IntPtr MainClientHandle(){
  var main=clients.Find(v=>v.slot==1);
  return main==null?IntPtr.Zero:main.h;
 }
 IntPtr MainActivationTarget(IntPtr foreground){
  IntPtr main=MainClientHandle();
  return main==foreground?IntPtr.Zero:main;
 }
 IntPtr cycleOrigin,cycleTarget;
 int cyclePid,cycleId;
 long cycleStarted,cycleCheckAt;
 bool cycleRetried;
 int SlotOf(IntPtr h){
  var c=clients.Find(v=>v.h==h);
  return c==null?0:c.slot;
 }
 static bool ActivateClient(IntPtr h){
  if(IsIconic(h))ShowWindow(h,9);
  return SetForegroundWindow(h);
 }
 bool ValidClient(IntPtr h){
  int pid;
  return h!=IntPtr.Zero && IsWindowVisible(h) && GetWindowThreadProcessId(h,out pid)!=0 &&
   clients.Exists(v=>v.slot==1 && v.h==h && v.pid==pid);
 }
 void ActivateMainClient(string source,long wait){
  cycleTarget=IntPtr.Zero;
  IntPtr origin=GetForegroundWindow();
  if(!ValidClient(MainClientHandle()))SyncClients(ClientWindows());
  IntPtr target=MainActivationTarget(origin);
  if(target==IntPtr.Zero)return;
  int id=++cycleId;
  bool request=target!=origin && ValidClient(target) && GetForegroundWindow()==origin;
  bool ok=false;
  if(request){
   cycleOrigin=origin;
   cycleTarget=target;
   cyclePid=clients.Find(v=>v.h==target).pid;
   cycleRetried=false;
   cycleStarted=uptime.ElapsedMilliseconds;
   cycleCheckAt=cycleStarted+150;
   ok=ActivateClient(target);
  }
  Log("Main activation input #"+id+" source="+source+" clients="+clients.Count+" from="+SlotOf(origin)+" to="+SlotOf(target)+" waitMs="+wait+" registered="+cycleRegistered+" atMs="+lastCycleAt);
  if(request)Log("Main activation request #"+id+" accepted="+ok);
 }
 static bool CanRetryCycle(IntPtr origin,IntPtr current,bool retried,long elapsed){
  return !retried && origin!=IntPtr.Zero && current==origin && elapsed<=500;
 }
 void VerifyCycle(){
  IntPtr target=cycleTarget;
  if(target==IntPtr.Zero || uptime.ElapsedMilliseconds<cycleCheckAt)return;
  cycleTarget=IntPtr.Zero;
  IntPtr current=GetForegroundWindow();
  long elapsed=uptime.ElapsedMilliseconds-cycleStarted;
  int pid;
  bool valid=GetWindowThreadProcessId(target,out pid)!=0 && pid==cyclePid && SlotOf(target)==1;
  bool success=valid && current==target;
  Log("Main activation result #"+cycleId+" elapsedMs="+elapsed+" target="+SlotOf(target)+" active="+SlotOf(current)+" success="+success);
  if(success||!valid||assigning||!cycleEnabled||!IsWindowVisible(target))return;
  // Do not reclaim focus after the user switched elsewhere or the UI stalled.
  if(!CanRetryCycle(cycleOrigin,current,cycleRetried,elapsed))return;
  cycleRetried=true;
  cycleTarget=target;
  cycleCheckAt=uptime.ElapsedMilliseconds+250;
  bool ok=ActivateClient(target);
  Log("Main activation retry #"+cycleId+" accepted="+ok);
 }
 void QueueRestore(ClientSlot c){SavedRect r;if(!restoreEnabled||!positions.TryGetValue(c.slot.ToString(),out r)||r==null||r.W<100||r.H<100)return;c.restoreTarget=r;c.restoreUntil=uptime.ElapsedMilliseconds+5000;}
 [DllImport("dwmapi.dll")]
 static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out RECT value,int size);
 const int RestoreTolerance=20;
 static int RestoreAxis(int saved,int current,int start,int end,int length){
  // Keep exact outer coordinates at the edge, even when DWM reports no margins.
  int last=Math.Max(start,end-length);
  long low=(long)start-RestoreTolerance,high=(long)last+RestoreTolerance;
  int target=saved<low?start:saved>high?last:saved;
  // Don't nudge one aligned axis while restoring the other. An off-screen
  // window must still be brought back even if it is close to its saved origin.
  if(current>=low&&current<=high&&Math.Abs((long)current-target)<=RestoreTolerance)
   return current;
  return target;
 }
 static Point RestoreOrigin(SavedRect saved,RECT actual,Rectangle area){
  return new Point(
   RestoreAxis(saved.X,actual.L,area.Left,area.Right,actual.R-actual.L),
   RestoreAxis(saved.Y,actual.T,area.Top,area.Bottom,actual.B-actual.T));
 }
 static string FrameMargins(IntPtr hwnd,RECT actual){
  // DWM is diagnostic only. Missing or zero borders cannot move a client.
  try{
   RECT v;
   if(DwmGetWindowAttribute(hwnd,9,out v,Marshal.SizeOf(typeof(RECT)))==0&&v.R>v.L&&v.B>v.T)
    return (v.L-actual.L)+","+(v.T-actual.T)+","+(actual.R-v.R)+","+(actual.B-v.B);
  }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
  return "unknown";
 }
 bool RestoreClient(ClientSlot c){
  var r=c.restoreTarget;
  if(r==null)return c.restoreFailed;
  if(!restoreEnabled){c.restoreTarget=null;return false;}
  if(IsIconic(c.h)||IsZoomed(c.h)||!IsWindowVisible(c.h))return true;
  RECT actual;
  if(!GetWindowRect(c.h,out actual)||actual.R-actual.L<100||actual.B-actual.T<100)return true;
  var area=Screen.FromRectangle(new Rectangle(r.X,r.Y,r.W,r.H)).WorkingArea;
  Point target=RestoreOrigin(r,actual,area);
  bool match=actual.L==target.X&&actual.T==target.Y;
  if(!c.restoreLogged){
   Log("Client restore slot="+c.slot+" saved="+r.X+","+r.Y+" before="+actual.L+","+actual.T+
    " target="+target.X+","+target.Y+" area="+area+" marginsLTRB="+FrameMargins(c.h,actual)+
    " action="+(match?"keep":"move"));
   c.restoreLogged=true;
  }
  if(!match){
   if(!SetWindowPos(c.h,IntPtr.Zero,target.X,target.Y,0,0,0x0015))
    Log("Client position restore failed: slot "+c.slot+" error "+Marshal.GetLastWin32Error());
   else{
    RECT after;
    if(GetWindowRect(c.h,out after)){
     Log("Client restore slot="+c.slot+" after="+after.L+","+after.T);
     match=after.L==target.X&&after.T==target.Y;
    }
   }
  }
  // Once aligned, leave subsequent manual adjustments alone.
  if(match||uptime.ElapsedMilliseconds>=c.restoreUntil){
   c.restoreTarget=null;
   if(match)Log("Client position restored: slot "+c.slot);
   else{c.restoreFailed=true;Log("Client position not confirmed: slot "+c.slot);Log("Saved position protected: slot "+c.slot);}
  }
  return true;
 }
 void RefreshClients(bool force){if(!force&&uptime.ElapsedMilliseconds<nextSearch)return;SyncClients(ClientWindows());nextSearch=uptime.ElapsedMilliseconds+500;if(!restoreEnabled){foreach(var c in clients){c.restoreTarget=null;c.restoreFailed=false;}return;}bool changed=false;foreach(var c in clients){if(RestoreClient(c))continue;RECT r;if(IsIconic(c.h)||IsZoomed(c.h)||!GetWindowRect(c.h,out r)||r.R-r.L<100||r.B-r.T<100)continue;SavedRect old;if(!positions.TryGetValue(c.slot.ToString(),out old)||old==null||old.X!=r.L||old.Y!=r.T||old.W!=r.R-r.L||old.H!=r.B-r.T){positions[c.slot.ToString()]=new SavedRect{X=r.L,Y=r.T,W=r.R-r.L,H=r.B-r.T};changed=true;}}if(changed||positionsDirty)try{positionsDirty=true;Directory.CreateDirectory(Path.GetDirectoryName(DataFile("client_positions.json")));File.WriteAllText(DataFile("client_positions.json"),Json().Serialize(positions));positionsDirty=false;Log("Client positions saved: "+positions.Count);}catch(Exception e){Log("Position save: "+e.Message);}}
 bool retryTarget;
 void PublishTarget(IntPtr h){
  retryTarget=false;
  if(dropFolder==null)return;
  try{
   string path=Path.Combine(dropFolder,"target.txt"),tmp=path+".tmp";
   File.WriteAllText(tmp,h.ToInt64().ToString());
   if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
  }catch(Exception e){retryTarget=true;Log("Target sync: "+e.Message);}
 }
 bool MeasurementPaused(){return paused||(huntStarted&&!huntTime.IsRunning);}
 string lastPausePath="",lastPauseValue="";
 void SyncDropPause(){try{if(string.IsNullOrEmpty(dropFolder))return;string p=Path.Combine(dropFolder,"pause.txt"),v=(!huntTime.IsRunning||paused)?"1":"0";if(p==lastPausePath&&v==lastPauseValue&&File.Exists(p))return;string tmp=p+".tmp";File.WriteAllText(tmp,v);if(File.Exists(p))File.Replace(tmp,p,null);else File.Move(tmp,p);lastPausePath=p;lastPauseValue=v;}catch(Exception e){Log("Pause sync: "+e.Message);}}
 void SetManualPause(bool value){paused=value;if(!value){pauseWaitForEnd=false;ResetResumeEvidence();}SyncDropPause();}
 string CaptureMode(){if(dropFolder==null)return "대기";try{return File.ReadAllText(Path.Combine(dropFolder,"capture_mode.txt")).Trim();}catch{return "--";}}
 bool pauseWaitForEnd=false, lastObservedClock=false, lastObservedResult=false;
 long firstResumeClock=-1, quietSince=-1, lastQuietFrame=-1;
 bool clockObscured;
 void ResetResumeEvidence(){firstResumeClock=quietSince=lastQuietFrame=-1;}
 void TogglePause(){if(assigning)return;ToggleMeasurement();Checkpoint();Invalidate();if(opacitySettings!=null)opacitySettings.Invalidate();}
 void ToggleMeasurement(){if(paused||!huntTime.IsRunning){SetManualPause(false);InterruptCount();BeginHunt();idleSince=uptime.ElapsedMilliseconds;}else{pauseWaitForEnd=!lastObservedResult&&(battleStart>=0||pendingBattle||lastObservedClock);SetManualPause(true);InterruptCount();}}
 bool TryPrice(string name,out long v){return prices.TryGetValue(name,out v);}
 void SavePrices(){string path=DataFile("custom_prices.json"),tmp=path+".tmp";File.WriteAllText(tmp,Json().Serialize(prices));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
 void Reprice(){var list=new System.Collections.Generic.List<DropItem>();long total=0;foreach(var r in CombinedDrop()){long v;bool custom=TryPrice(r.name,out v);if(!custom&&r.subtotal==0&&r.name!="현자의원석 (미확정)")continue;long sub=custom?v*r.quantity:r.subtotal;list.Add(new DropItem{name=r.name,quantity=r.quantity,subtotal=sub});total+=sub;}SetDrops(new DropState{items=list.ToArray(),total=total});}
 void EditPrice(string name,long current){using(var d=new PriceDialog(this,name,current)){if(d.ShowDialog()!=DialogResult.OK)return;if(d.restore)prices.Remove(name);else prices[name]=d.price;try{SavePrices();}catch(Exception e){Log(e.Message);}Reprice();if(hourlyMinute>0)hourly=(long)(dropTotal*3600.0/Math.Max(1,HuntElapsed.TotalSeconds));Invalidate();}}
 class KeyDialog:Painted{public Keys chosen;bool cycle;public KeyDialog(CEX o,bool c):base(o,440,220){cycle=c;Text="단축키 설정";}protected override void OnPaint(PaintEventArgs e){Setup(e.Graphics);Center(e.Graphics,cycle?"본클라 활성화 키를 눌러주세요.":"일시정지 핫키로 사용할 키를 눌러주세요.",new Rectangle(12,25,416,55),Ink);Center(e.Graphics,"현재: "+(cycle?owner.cycleKey:owner.hotkey),new Rectangle(12,90,416,40),Accent,22);Center(e.Graphics,"ESC · 취소",new Rectangle(12,155,416,40),Muted);}protected override bool ProcessCmdKey(ref Message m,Keys k){if(k==Keys.Escape){DialogResult=DialogResult.Cancel;Close();return true;}Keys code=k&Keys.KeyCode;if(code==Keys.ShiftKey||code==Keys.ControlKey||code==Keys.Menu||code==Keys.LWin||code==Keys.RWin)return true;chosen=k;DialogResult=DialogResult.OK;Close();return true;}}
 class PriceDialog:Painted{public long price;public bool restore;TextBox input;public PriceDialog(CEX o,string name,long current):base(o,440,240){Text=name;input=new TextBox{Text=current.ToString(),Font=new Font("Malgun Gothic",16),Bounds=new Rectangle((int)(24*scale),(int)(85*scale),(int)(392*scale),(int)(35*scale))};Controls.Add(input);input.SelectAll();}protected override void OnPaint(PaintEventArgs e){Setup(e.Graphics);Center(e.Graphics,Text,new Rectangle(12,15,416,40),Ink);Txt(e.Graphics,"개당 가격 (냥)",14,Muted,24,58);Center(e.Graphics,"기본값 복원",new Rectangle(20,155,135,55),Muted);Center(e.Graphics,"취소",new Rectangle(170,155,100,55),Muted);Fill(e.Graphics,new Rectangle(280,155,136,55),Selected);Center(e.Graphics,"저장",new Rectangle(280,155,136,55),Accent);}protected override void OnMouseUp(MouseEventArgs e){var p=Logical(e.Location);if(p.Y<155||p.Y>210)return;if(p.X<155){restore=true;DialogResult=DialogResult.OK;}else if(p.X<280)DialogResult=DialogResult.Cancel;else{if(!long.TryParse(input.Text.Replace(",",""),out price)||price<0||price>1000000000000L){MessageBox.Show("0~1조 냥 사이의 정수를 입력하세요.");return;}DialogResult=DialogResult.OK;}Close();}}

 static string Money(long n){return n>=100000000?(n/100000000.0).ToString("0.00")+"억":n>=10000?(n/10000.0).ToString("0.0")+"만":n.ToString("N0");}
 long restoredTicks; DropState priorDrop=new DropState();
 // Both clocks accumulate independently. The session stopwatch still controls
 // idle pause, updates and drop collection, including delayed post-battle loot.
 struct CombatDuration {
  public long milliseconds;
  long start,last;
  bool tracking,confirmed;
  public bool IsCounting{get{return confirmed;}}
  public void Stop(){tracking=confirmed=false;}
  public void Sample(long now,bool clock,bool active,bool end){
   // Only bridge short detection gaps bounded by battle evidence.
   if(tracking && (now<last || now-last>600))Stop();
   if(end){
    if(confirmed)milliseconds+=now-last;
    Stop();return;
   }
   if(!clock)return;
   if(!tracking){tracking=true;start=now;}
   if(active){
    milliseconds+=now-(confirmed?last:start);
    confirmed=true;
   }
   last=now;
  }
 }
 CombatDuration combatDuration;
 bool battleOnly;
 // A stopped combat clock affects the time color only. Field drops remain enabled.
 bool ShowPausedTime(){return MeasurementPaused()||(battleOnly&&!combatDuration.IsCounting);}
 TimeSpan SessionElapsed{get{return TimeSpan.FromTicks(restoredTicks)+huntTime.Elapsed;}}
 TimeSpan HuntElapsed{get{return battleOnly?TimeSpan.FromMilliseconds(combatDuration.milliseconds):SessionElapsed;}}
 void SelectBattleTime(bool enabled){
  battleOnly=enabled;
  double seconds=HuntElapsed.TotalSeconds;
  hourlyMinute=(long)(seconds/30);
  hourly=hourlyMinute>0?(long)(dropTotal*3600.0/seconds):0;
 }
 void RestoreClocks(UpdateState v){
  restoredTicks=v.ticks;
  // Older updates retained completed battle durations for the average.
  combatDuration=new CombatDuration{milliseconds=v.combatMs??(long)Math.Round(v.seconds*1000)};
 }
 void ResetClocks(){
  huntTime.Reset();restoredTicks=0;combatDuration=new CombatDuration();
 }
 DropItem[] CombinedDrop(){var d=new System.Collections.Generic.Dictionary<string,DropItem>();foreach(var state in new[]{priorDrop,rawDrop})foreach(var r in state.items??new DropItem[0]){DropItem x;if(!d.TryGetValue(r.name,out x)){x=new DropItem{name=r.name};d.Add(r.name,x);}x.quantity+=r.quantity;x.subtotal+=r.subtotal;}return new System.Collections.Generic.List<DropItem>(d.Values).ToArray();}
 public class UpdateState {public object[][] visible{get;set;}public long? combatMs{get;set;}public long ticks{get;set;}public int battles{get;set;}public int measured{get;set;}public double seconds{get;set;}public bool started{get;set;}public bool paused{get;set;}public bool running{get;set;}public DropItem[] items{get;set;}}
 string UpdateStatePath(){return DataFile("update-session.json");}
 string HistoryPath(){return DataFile("hunt-history.json");}
 bool deleteOnExit,userExit,historyError;
 DropState savedRaw;
 UpdateState savedHistory;
 long retrySave;
 UpdateState CaptureHistory(){
  return new UpdateState{ticks=SessionElapsed.Ticks,combatMs=combatDuration.milliseconds,battles=battles,
   measured=measuredBattles,seconds=totalBattleSeconds,started=huntStarted,paused=paused,
   running=huntTime.IsRunning,items=CombinedDrop(),visible=rawDrop.visible};
 }
 static void WriteAtomic(string path,string content,string backup){
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  string tmp=path+".tmp";
  File.WriteAllText(tmp,content,new System.Text.UTF8Encoding(false));
  if(File.Exists(path))File.Replace(tmp,path,backup,true);else File.Move(tmp,path);
 }
 UpdateState ReadHistory(string path){
  if(!File.Exists(path))return null;
  try{
   var v=Json().Deserialize<UpdateState>(File.ReadAllText(path));
   if(v==null||v.items==null||v.battles<0||v.measured<0||v.ticks<0||v.ticks>TimeSpan.MaxValue.Ticks/2||
      v.combatMs<0||v.combatMs>TimeSpan.MaxValue.TotalMilliseconds/2||v.seconds<0||Double.IsNaN(v.seconds)||
      v.seconds>TimeSpan.MaxValue.TotalSeconds/2||Array.Exists(v.items,r=>r==null||String.IsNullOrEmpty(r.name)||r.quantity<0))
    throw new InvalidDataException("Invalid hunt history");
   if(v.visible!=null&&Array.Exists(v.visible,row=>row==null||row.Length!=2||!(row[0] is string)||!(row[1] is int)))v.visible=null;
   return v;
  }catch(Exception e){Log("Hunt history read: "+e.Message);return null;}
 }
 void ApplyHistory(UpdateState v){
  // Restore measured durations only. Wait for a real battle before starting the clock.
  ResetClocks();RestoreClocks(v);battles=v.battles;measuredBattles=v.measured;
  totalBattleSeconds=v.seconds;huntStarted=v.started;SetManualPause(v.paused);
  priorDrop=new DropState{items=v.items};
  // The new worker starts at zero. Keep visible rows only for duplicate suppression.
  rawDrop=new DropState{items=new DropItem[0],visible=v.visible};
  lastDropJson=v.visible==null?null:Json().Serialize(rawDrop);
  Reprice();SelectBattleTime(battleOnly);
 }
 bool HistoryChanged(){
  if(!huntStarted&&battles==0&&(priorDrop.items==null||priorDrop.items.Length==0)&&
     (rawDrop.items==null||rawDrop.items.Length==0))return false;
  var v=savedHistory;
  return v==null||savedRaw!=rawDrop||v.paused!=paused||v.running!=huntTime.IsRunning||
   v.battles!=battles||v.measured!=measuredBattles||v.started!=huntStarted||
   SessionElapsed.Ticks-v.ticks>=5*TimeSpan.TicksPerSecond||
   (!huntTime.IsRunning&&(SessionElapsed.Ticks!=v.ticks||combatDuration.milliseconds!=v.combatMs));
 }
 bool SaveHistory(string path){
  try{
   if(pendingClearTransfer!=null&&!ClearHistory(path,pendingClearTransfer))
    throw new IOException("Previous session cleanup incomplete");
   var v=CaptureHistory();
   WriteAtomic(path,Json().Serialize(v),path+".bak");
   savedHistory=v;savedRaw=rawDrop;retrySave=0;historyError=false;return true;
  }catch(Exception e){
   retrySave=uptime.ElapsedMilliseconds+5000;
   if(!historyError){
    historyError=true;Log("Hunt history save: "+e.Message);
    if(tray!=null)tray.ShowBalloonTip(5000,"CUCKOO","사냥 기록을 저장할 수 없습니다. 저장 공간과 권한을 확인해 주세요.",ToolTipIcon.Warning);
   }
   return false;
  }
 }
 void Checkpoint(){
  if(sessionCleared)return;
  if(uptime.ElapsedMilliseconds>=retrySave&&HistoryChanged())SaveHistory(HistoryPath());
 }
 string pendingClearTransfer;
 void RecoverHistory(string path,string transfer,bool updating){
  // A confirmed shutdown may have interrupted cleanup between files.
  if(File.Exists(path+".clear")){
   if(!ClearHistory(path,transfer))pendingClearTransfer=transfer;
   return;
  }
  var handoff=updating?ReadHistory(transfer):null;
  var primary=ReadHistory(path);
  var v=handoff??primary??ReadHistory(path+".bak");
  if(v==null&&!updating)v=ReadHistory(transfer);
  if(v==null)return;
  ApplyHistory(v);
  if(primary==null||handoff!=null){
   // Never rotate a corrupt primary over the last usable backup.
   if(primary==null)File.Delete(path);
   if(!SaveHistory(path))return;
  }else{savedHistory=v;savedRaw=rawDrop;}
  File.Delete(transfer);
 }
 void RestoreUpdate(){
  var a=Environment.GetCommandLineArgs();
  bool updated=a.Length>1&&a[1]=="--updated";
  try{
   RecoverHistory(HistoryPath(),UpdateStatePath(),updated||(a.Length>1&&a[1]=="--skip-update"));
   if(updated)tray.ShowBalloonTip(5000,"CUCKOO 업데이트 완료",Text+" / 변경사항: GitHub Releases",ToolTipIcon.Info);
  }catch(Exception e){Log(e.ToString());}
 }
 bool ClearHistory(string path,string transfer){
  try{
   foreach(string file in new[]{transfer+".tmp",transfer,path+".tmp",path+".bak",path,path+".clear"})File.Delete(file);
   pendingClearTransfer=null;
   savedHistory=null;savedRaw=null;retrySave=0;historyError=false;return true;
  }catch(Exception e){Log("Hunt history reset: "+e.Message);return false;}
 }
 bool sessionCleared;
 const int EndSessionMessage=0x0016;
 bool ShouldClearSession(int message,IntPtr confirmed,IntPtr flags){
  // WM_QUERYENDSESSION is provisional. Only accept a confirmed shutdown,
  // restart or logoff, never Restart Manager app replacement or forced close.
  const long closeApp=1,critical=0x40000000;
  return message==EndSessionMessage&&confirmed!=IntPtr.Zero&&
   (flags.ToInt64()&(closeApp|critical))==0&&deleteOnExit&&!quitting&&!sessionCleared;
 }
 void ClearSession(string path,string transfer){
  sessionCleared=true;
  try{
   Directory.CreateDirectory(Path.GetDirectoryName(path));
   using(var marker=new FileStream(path+".clear",FileMode.Create,FileAccess.Write,FileShare.None)){
    marker.WriteByte(1);marker.Flush(true);
   }
  }catch(Exception e){Log("Shutdown marker: "+e.Message);}
  ClearHistory(path,transfer);
 }
 bool ClearOnClose(){return userExit&&deleteOnExit;}
 void FinishHistory(){
  if(sessionCleared)return;
  huntTime.Stop();
  if(ClearOnClose()){
   if(ClearHistory(HistoryPath(),UpdateStatePath()))return;
   MessageBox.Show("사냥 기록을 삭제하지 못했습니다. 다음 실행 때 기록이 남아 있을 수 있습니다.","CUCKOO");
  }
  string folder=dropFolder??finalFolder;
  if(dropWorker!=null){
   try{
    File.WriteAllText(Path.Combine(folder,"stop.txt"),"1");
    dropWorker.WaitForExit(800);
   }catch(Exception e){Log("Final OCR snapshot: "+e.Message);}
  }
  if(folder!=null)ReadSnapshot(folder);
  if(HistoryChanged())SaveHistory(HistoryPath());
 }
 volatile bool checkingUpdate; volatile CexUpdate.Download pendingUpdate; long nextUpdateCheck;
 void StartUpdateCheck(){if(checkingUpdate||pendingUpdate!=null||uptime.ElapsedMilliseconds<nextUpdateCheck)return;checkingUpdate=true;nextUpdateCheck=uptime.ElapsedMilliseconds+300000;System.Threading.ThreadPool.QueueUserWorkItem(delegate{try{pendingUpdate=CexUpdate.Fetch();}finally{checkingUpdate=false;}});}
 void PollUpdate(){if(sessionCleared||pendingClearTransfer!=null)return;if(uptime.ElapsedMilliseconds>=nextUpdateCheck)StartUpdateCheck();var u=pendingUpdate;if(u==null)return;if(workerStopping||finalFolder!=null||(trackedGame==IntPtr.Zero&&dropWorker!=null)||assigning||Application.OpenForms.Count>1||huntTime.IsRunning||pendingBattle||battleStart>=0||(!fieldSeen&&trackedGame!=IntPtr.Zero))return;try{if(dropFolder!=null&&!ReadSnapshot(dropFolder))return;WriteAtomic(UpdateStatePath(),Json().Serialize(CaptureHistory()),null);CexUpdate.Launch(u);pendingUpdate=null;quitting=true;Close();}catch(Exception e){Log(e.ToString());pendingUpdate=null;try{File.Delete(UpdateStatePath());File.Delete(u.path);}catch{}}}
 const int IdleScanMs=2000, WorkerGraceMs=30000;
 long idleSinceOcr=-1, nextWorkerRetry, workerStarted, nextCleanup;
 volatile bool workerStopping;
 string finalFolder; int finalAttempts;
 static bool GraceExpired(long since,long now){return since>=0 && now-since>=WorkerGraceMs;}
 static string TrayState(bool present,bool stopped){
  return !present?"거상 실행 대기":stopped?"일시정지":"실행 중";
 }
 void SetActivity(bool present,bool minimized){
  int interval=present?100:IdleScanMs;
  if(timer.Interval!=interval)timer.Interval=interval;
  if(present && !keyTimer.Enabled){
   pauseDown=true;ResetCycle();keyTimer.Start();
  }else if(!present && keyTimer.Enabled){
   keyTimer.Stop();ResetCycle();
   if(pauseRegistered)UnregisterHotKey(Handle,902);
   if(cycleRegistered)UnregisterHotKey(Handle,901);
   pauseRegistered=cycleRegistered=false;registeredPauseKey=registeredKey=Keys.None;
  }
  string tip="CUCKOO v"+CexUpdate.CurrentVersion+" · "+TrayState(present,minimized||MeasurementPaused());
  if(tray.Text!=tip)tray.Text=tip;
 }
 void StartDrop(){
  SetDrops(new DropState());hourly=0;hourlyMinute=0;rawDrop=new DropState();
  lastDropJson=null;finalFolder=null;nextWorkerRetry=nextDropRead=0;idleSinceOcr=-1;
 }
 void ServiceWorker(bool present,long now){
  if(workerStopping)return;
  if(finalFolder!=null){
   if(!ReadSnapshot(finalFolder)){
    if(++finalAttempts<3)return;
    Log("OCR final snapshot unavailable; keeping last valid totals");
   }
   finalFolder=null;
  }
  if(retryTarget)PublishTarget(trackedGame);
  if(!present){
   if(idleSinceOcr<0)idleSinceOcr=now;
   if(dropWorker!=null){
    SyncDropPause();
    ReadDrop();
    if(dropWorker.HasExited||GraceExpired(idleSinceOcr,now)){
     StopAndPreserve();
     Log("OCR standby: worker stopped");
    }
   }
   return;
  }
  idleSinceOcr=-1;
  if(dropWorker==null){
   if(now>=nextWorkerRetry)LaunchDrop();
   return;
  }
  SyncDropPause();ReadDrop();
  if(now<nextWorkerRetry)return;
  nextWorkerRetry=now+5000;
  if(!dropWorker.HasExited && now-workerStarted<=60000)return;
  string hb=Path.Combine(dropFolder,"heartbeat.txt");
  if(!dropWorker.HasExited && File.Exists(hb) && DateTime.UtcNow-File.GetLastWriteTimeUtc(hb)<=TimeSpan.FromSeconds(60))return;
  Log("OCR watchdog: "+(dropWorker.HasExited?"exit "+dropWorker.ExitCode:"heartbeat timeout"));
  StopAndPreserve();
 }
 void LaunchDrop(){
  if(trackedGame==IntPtr.Zero||workerStopping||dropWorker!=null)return;
  try{
   workerStarted=uptime.ElapsedMilliseconds;nextWorkerRetry=workerStarted+5000;
   // New directory per process keeps the old event history and stop signal isolated.
   dropFolder=Path.Combine(DataFile("sessions"),Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(dropFolder);
   SeedWorker(dropFolder,lastDropJson);
   SyncDropPause();PublishTarget(trackedGame);string root=PackageRoot;
 var psi=new ProcessStartInfo(Path.Combine(root,"worker.exe"),"--live --bridge --output \""+dropFolder+"\""){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
 psi.EnvironmentVariables["PYTHONUNBUFFERED"]="1";psi.EnvironmentVariables["PYTHONIOENCODING"]="utf-8:backslashreplace";psi.StandardOutputEncoding=System.Text.Encoding.UTF8;psi.StandardErrorEncoding=System.Text.Encoding.UTF8;
 dropWorker=new Process();dropWorker.StartInfo=psi;
 string session=dropFolder;
 dropWorker.OutputDataReceived+=(sender,e)=>{if(e.Data!=null)WorkerLog(session,e.Data);};
 dropWorker.ErrorDataReceived+=(sender,e)=>{if(e.Data!=null)WorkerLog(session,"ERROR: "+e.Data);};
 if(!dropWorker.Start())throw new IOException("Worker failed to start");
 dropWorker.BeginOutputReadLine();dropWorker.BeginErrorReadLine();
 Log("OCR worker started: PID "+dropWorker.Id+" session "+session);
 }catch(Exception ex){Log(ex.ToString());StopDrop();}}
 static readonly object workerLogLock=new object();
 static void WorkerLog(string session,string message){try{lock(workerLogLock){string path=Path.Combine(session,"worker.log");if(File.Exists(path)&&new FileInfo(path).Length>5*1024*1024){File.Delete(path+".1");File.Move(path,path+".1");}File.AppendAllText(path,DateTime.Now.ToString("s")+" "+message+Environment.NewLine,System.Text.Encoding.UTF8);}}catch{}}
 static void SeedWorker(string folder,string payload){
  // The Python baseline already includes rawDrop. Never add it to priorDrop a second time.
  if(!String.IsNullOrEmpty(payload))File.WriteAllText(Path.Combine(folder,"live.json"),payload,new System.Text.UTF8Encoding(false));
 }
 void StopAndPreserve(){
  finalFolder=dropFolder;finalAttempts=0;
  StopDrop();
 }
 void StopDrop(){
  Process p=dropWorker;string folder=dropFolder;
  dropFolder=null;dropWorker=null;retryTarget=false;
  if(p==null)return;
  try{File.WriteAllText(Path.Combine(folder,"stop.txt"),"1");}catch(Exception ex){Log("OCR stop signal: "+ex.Message);}
  workerStopping=true;
  // Let the one-file worker flush records and close capture without blocking the UI.
  System.Threading.ThreadPool.QueueUserWorkItem(delegate{
   try{if(!p.WaitForExit(8000)){Log("OCR stop timeout");p.Kill();p.WaitForExit(2000);}}
   catch(Exception ex){Log("OCR stop: "+ex.Message);}
   finally{p.Dispose();workerStopping=false;}
  });
 }
 void ReadDrop(){
  if(dropFolder==null||uptime.ElapsedMilliseconds<nextDropRead)return;
  nextDropRead=uptime.ElapsedMilliseconds+1000;
  ReadSnapshot(dropFolder);
 }
 bool ReadSnapshot(string folder){
  try{
   string path=Path.Combine(folder,"live.json");
   if(!File.Exists(path))return lastDropJson==null;
   string payload;
   // The worker atomically replaces this path, including during a read.
   using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
   using(var reader=new StreamReader(stream))payload=reader.ReadToEnd();
   if(payload==lastDropJson)return true;
   var state=Json().Deserialize<DropState>(payload);
   if(state==null||state.items==null||Array.Exists(state.items,x=>x==null||String.IsNullOrEmpty(x.name)||x.quantity<0))
    throw new InvalidDataException("Invalid OCR snapshot");
   rawDrop=state;Reprice();lastDropJson=payload;return true;
  }catch(Exception ex){Log("Drop read: "+ex.Message);return false;}
 }
 static readonly System.Collections.Generic.HashSet<string> sessionFiles=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase){
  "events.csv","live.json","live.tmp","worker.log","worker.log.1","target.txt","target.txt.tmp","heartbeat.txt","pause.txt","pause.txt.tmp",
  "capture_mode.txt","capture_error.txt","layout.txt","layout.txt.tmp","stop.txt","summary.json"
 };
 static bool IsLink(FileSystemInfo item){return (item.Attributes&FileAttributes.ReparsePoint)!=0;}
 static int CleanSessions(string root,string keep,DateTime cutoff){
  var parent=new DirectoryInfo(root);
  if(!parent.Exists||IsLink(parent)||parent.Parent==null||IsLink(parent.Parent))return 0;
  int removed=0;
  foreach(var dir in parent.GetDirectories())try{
   Guid id;
   if(!Guid.TryParseExact(dir.Name,"N",out id)||String.Equals(dir.FullName,keep,StringComparison.OrdinalIgnoreCase)
      ||IsLink(dir)||dir.LastWriteTimeUtc>=cutoff||dir.GetDirectories().Length!=0)continue;
   var files=dir.GetFiles();
   if(!Array.Exists(files,f=>f.Name=="events.csv"||f.Name=="worker.log")||!Array.Exists(files,f=>f.Name=="target.txt"))continue;
   if(Array.Exists(files,f=>IsLink(f)||f.IsReadOnly||!sessionFiles.Contains(f.Name)||f.LastWriteTimeUtc>=cutoff))continue;
   foreach(var file in files)file.Delete();
   dir.Delete(false);removed++;
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return removed;
 }
 void ScheduleCleanup(long now){
  if(now<nextCleanup)return;
  nextCleanup=now+86400000;
  string root=DataFile("sessions"),keep=dropFolder;
  System.Threading.ThreadPool.QueueUserWorkItem(delegate{
   try{
    int removed=CleanSessions(root,keep,DateTime.UtcNow.AddDays(-30));
    if(removed>0)Log("Expired OCR sessions removed: "+removed);
   }catch(Exception ex){Log("Session cleanup: "+ex.Message);}
  });
 }
 readonly BaekchilReminder baekchil = new BaekchilReminder(Path.GetDirectoryName(OpacityPath()));
 bool baekchilEnabled;
 long retryBaekchilAt;
 void PollBaekchil(){
  if(uptime.ElapsedMilliseconds<retryBaekchilAt)return;
  try {
   if(baekchil.Poll(DateTime.Now, text => tray.ShowBalloonTip(5000,"CUCKOO",text,ToolTipIcon.Info)))
    baekchilEnabled = baekchil.Enabled;
  } catch(Exception ex) {
   retryBaekchilAt=uptime.ElapsedMilliseconds+60000;
   Log("Baekchil reminder: "+ex.Message);
  }
 }
 void ToggleBaekchil(){
  try {
   baekchil.Enabled = !baekchilEnabled;
   baekchilEnabled = baekchil.Enabled;
  } catch(Exception ex) {
   Log("Baekchil settings: "+ex.Message);
   MessageBox.Show("백칠퀘 알림 설정을 저장하지 못했습니다.","CUCKOO",MessageBoxButtons.OK,MessageBoxIcon.Warning);
  }
 }
 NotifyIcon tray; bool quitting=false, overlayEnabled=true;
 Timer timer=new Timer(),keyTimer=new Timer(); double ratio=0; bool hasValue=false;
 int battles=0; Stopwatch missingTime=new Stopwatch(); bool fieldSeen=false, pendingBattle=false;
 IntPtr trackedGame=IntPtr.Zero;
 Stopwatch huntTime=new Stopwatch(); bool huntStarted=false; long idleSince=-1;

 int measuredBattles=0; double totalBattleSeconds=0; long battleStart=-1,gaugeLostAt=-1; int huntClockFrames=0; bool battleInterrupted=false;
 string AverageText(){return measuredBattles==0?"--":Math.Round(totalBattleSeconds/measuredBattles,MidpointRounding.AwayFromZero).ToString("0")+"초";}
 static readonly int[,] BattleSamples=new int[,] {{82,38,60,34,11},{82,43,89,54,16},{82,48,23,8,0},{82,53,118,94,14},{82,58,34,14,0},{87,38,71,45,22},{87,43,186,155,46},{87,48,92,84,0},{87,53,53,16,0},{87,58,128,96,54},{92,38,53,29,3},{92,43,178,165,17},{92,48,20,5,0},{92,53,29,1,0},{92,58,56,39,0},{97,38,48,27,0},{97,43,175,150,50},{97,48,20,0,9},{97,53,72,48,11},{97,58,65,48,9},{102,38,12,3,0},{102,43,36,19,0},{102,48,44,22,0},{102,53,204,157,64},{102,58,0,4,0},{107,38,61,22,19},{107,43,53,18,0},{107,48,78,34,8},{107,53,62,16,0},{107,58,20,0,0},{112,38,221,226,183},{112,43,209,188,163},{112,48,211,198,166},{112,53,219,192,160},{112,58,210,188,141},{117,38,45,52,107},{117,43,4,65,145},{117,48,5,11,32},{117,53,109,170,243},{117,58,0,11,78},{122,38,0,23,81},{122,43,90,192,226},{122,48,88,203,239},{122,53,80,160,211},{122,58,68,171,223},{127,38,1,29,83},{127,43,122,209,246},{127,48,0,15,81},{127,53,42,105,166},{127,58,84,161,213},{132,38,53,89,161},{132,43,96,214,227},{132,48,39,123,204},{132,53,17,105,178},{132,58,7,75,159},{137,38,0,0,25},{137,43,0,0,8},{137,48,0,34,105},{137,53,78,180,235},{137,58,0,4,13},{142,38,21,12,0},{142,43,17,0,0},{142,48,22,0,0},{142,53,26,0,0},{142,58,18,0,0},{147,38,69,37,5},{147,43,51,33,0},{147,48,51,33,0},{147,53,49,31,0},{147,58,53,34,0},{152,38,67,41,29},{152,43,125,75,58},{152,48,48,26,6},{152,53,153,111,89},{152,58,32,8,0},{157,38,41,10,0},{157,43,157,133,82},{157,48,90,51,19},{157,53,41,11,0},{157,58,190,147,130},{162,38,39,9,0},{162,43,174,140,97},{162,48,36,14,0},{162,53,121,91,63},{162,58,168,141,107},{167,38,84,53,41},{167,43,184,156,118},{167,48,80,56,34},{167,53,134,101,76},{167,58,28,15,0},{172,38,27,0,1},{172,43,31,14,0},{172,48,91,60,37},{172,53,139,103,81},{172,58,4,0,0}};
 // The battle HUD may stay at 1024x768 coordinates even on a larger client.
 // Both regions must use the same layout. Never infer combat from gauge loss alone.
 static bool CheckFixedHud(double sx,double sy){
  return sx>=1 && sy>=1 && (sx>1 || sy>1);
 }
 void ReadBattleHud(IntPtr h,PT pt,double sx,double sy,out bool clock,out bool result){
  clockObscured=false;
  if(CheckFixedHud(sx,sy)){
   clock=BattleClockVisible(h,pt,1,1);
   if(clock){result=ResultVisible(h,pt,1,1);return;}
  }
  clock=BattleClockVisible(h,pt,sx,sy);
  result=ResultVisible(h,pt,sx,sy);
  if(!clock&&!result&&CheckFixedHud(sx,sy))result=ResultVisible(h,pt,1,1);
 }
 bool BattleClockVisible(IntPtr h,PT pt,double sx,double sy){
 Rectangle a=new Rectangle(pt.X,pt.Y,Math.Max(1,(int)Math.Round(180*sx)),Math.Max(1,(int)Math.Round(70*sy)));
 if(Visible&&Bounds.IntersectsWith(a)){clockObscured=true;return false;}
 foreach(int x in new int[]{20,90,165}){PT q=new PT(){X=pt.X+(int)(x*sx),Y=pt.Y+(int)(40*sy)};if(GetAncestor(WindowFromPoint(q),2)!=h){clockObscured=true;return false;}}
 using(var raw=new Bitmap(a.Width,a.Height))using(var b=new Bitmap(180,70)){
 using(var g=Graphics.FromImage(raw))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 using(var g=Graphics.FromImage(b)){g.InterpolationMode=sx>1.05?InterpolationMode.Bilinear:InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(raw,new Rectangle(0,0,180,70));}
 return MatchesClock(b);
 }}
 static bool MatchesClock(Bitmap b){
 int hits=0;for(int i=0;i<BattleSamples.GetLength(0);i++){Color c=b.GetPixel(BattleSamples[i,0],BattleSamples[i,1]);int d=Math.Abs(c.R-BattleSamples[i,2])+Math.Abs(c.G-BattleSamples[i,3])+Math.Abs(c.B-BattleSamples[i,4]);if(d<105)hits++;}
 if(hits>=BattleSamples.GetLength(0)*0.70)return true;
 int[,] border={{13,12,110,104,96},{25,12,115,108,99},{49,12,117,112,102},{55,12,118,110,102},{61,12,123,115,106},{13,14,123,116,107},{19,16,158,151,135},{59,16,123,117,111},{13,18,108,102,92},{69,18,113,106,96},{69,20,110,101,91},{69,24,111,103,92},{13,28,114,108,97},{69,34,148,142,126},{69,46,136,129,114},{25,54,97,92,82},{13,58,146,140,126},{21,58,135,130,113},{69,58,123,115,108},{21,62,126,121,103},{27,62,135,131,114},{39,62,151,148,134},{47,62,139,135,124},{69,62,128,122,111}};
 int best=0;
 for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++){int match=0;for(int i=0;i<border.GetLength(0);i++){Color p=b.GetPixel(border[i,0]+dx,border[i,1]+dy);if(Math.Abs(p.R-border[i,2])+Math.Abs(p.G-border[i,3])+Math.Abs(p.B-border[i,4])<65)match++;}if(match>best)best=match;}
 if(best<20&&!HasClockFrame(b))return false;
 int white=0;for(int y=26;y<51;y++)for(int x=28;x<53;x++){Color p=b.GetPixel(x,y);if(p.R>190&&p.G>190&&p.B>190)white++;}
 return white>=12&&white<=220;
 }
 // The clock is translucent. Resampling changes its absolute colors, but
 // each side still has two bright rails separated by a dark line.
 static bool ClockRails(Bitmap b,bool horizontal,int start,int edge){
  int[] levels=new int[10];
  for(int j=0;j<levels.Length;j++){
   int pos=edge+j-3;
   for(int k=start;k<start+32;k+=2)
    levels[j]+=(horizontal?b.GetPixel(k,pos):b.GetPixel(pos,k)).G;
  }
  for(int i=2;i<=4;i++){
   int first=levels[i],second=levels[i+3];
   int low=Math.Min(first,second);
   if(low>=16*50 && low-levels[i+2]>=16*20 &&
      first-levels[i-1]>=16*15 && second-levels[i+5]>=16*15)return true;
  }
  return false;
 }
 static bool HasClockFrame(Bitmap b){
  int sides=0;
  if(ClockRails(b,true,25,9))sides++;
  if(ClockRails(b,true,25,62))sides++;
  if(ClockRails(b,false,22,13))sides++;
  if(ClockRails(b,false,22,66))sides++;
  return sides>=3;
 }
 static readonly int[,] ResultSamples=new int[,] {{10,18,87,47,47},{14,18,88,50,48},{18,18,78,48,42},{22,18,100,89,74},{26,18,137,126,110},{30,18,202,191,173},{34,18,204,192,175},{42,18,193,183,166},{46,18,193,183,167},{218,18,212,200,179},{222,18,217,205,187},{226,18,183,171,152},{230,18,181,173,151},{234,18,172,163,144},{238,18,119,111,95},{242,18,16,2,0},{246,18,107,69,62},{250,18,82,45,38},{10,23,86,45,43},{14,23,88,51,49},{18,23,52,22,16},{26,23,111,102,88},{30,23,182,174,158},{34,23,197,188,172},{38,23,201,191,174},{42,23,152,142,125},{46,23,178,168,152},{218,23,207,196,177},{222,23,207,196,176},{226,23,184,173,153},{230,23,147,135,118},{234,23,147,136,120},{238,23,137,126,112},{242,23,32,13,3},{246,23,89,50,44},{250,23,97,59,53},{10,28,78,36,35},{14,28,91,56,51},{18,28,88,60,53},{22,28,97,88,75},{30,28,180,172,155},{42,28,179,169,152},{46,28,186,176,160},{218,28,214,204,185},{222,28,192,183,162},{226,28,207,198,177},{230,28,200,189,171},{234,28,142,130,115},{238,28,123,111,98},{242,28,23,4,0},{246,28,85,46,39},{250,28,93,54,49},{10,33,79,37,38},{14,33,103,68,63},{18,33,51,23,16},{22,33,87,79,66},{26,33,141,133,119},{34,33,169,160,144},{38,33,181,171,155},{218,33,187,174,157},{222,33,179,166,149},{226,33,210,197,180},{234,33,165,154,137},{238,33,136,125,110},{242,33,15,0,0},{246,33,81,42,36},{250,33,92,53,48},{10,38,90,49,50},{14,38,88,51,47},{18,38,75,45,39},{22,38,76,68,55},{34,38,169,159,143},{42,38,169,159,143},{46,38,190,180,164},{218,38,221,207,189},{222,38,202,190,172},{226,38,193,180,163},{238,38,124,112,99},{242,38,25,6,0},{246,38,104,65,58},{250,38,93,54,49},{10,43,82,42,42},{14,43,97,60,55},{18,43,62,33,27},{22,43,77,71,57},{30,43,156,146,130},{46,43,188,178,162},{222,43,158,145,128},{226,43,173,161,143},{230,43,178,165,149},{234,43,146,133,118},{238,43,122,110,97},{242,43,17,0,0},{246,43,91,52,46},{250,43,82,44,38},{10,48,74,35,32},{14,48,93,56,52},{18,48,55,25,19},{22,48,70,64,50},{30,48,153,143,127},{34,48,198,188,172},{46,48,184,174,158},{218,48,186,171,152},{222,48,151,137,119},{226,48,186,172,154},{230,48,179,166,149},{234,48,156,143,127},{238,48,97,85,71},{242,48,34,15,3},{246,48,100,61,55},{250,48,91,52,47},{10,53,87,48,45},{14,53,89,52,48},{18,53,62,31,26},{22,53,74,66,54},{26,53,118,109,95},{30,53,153,141,126},{34,53,164,152,137},{42,53,153,143,127},{230,53,149,137,119},{234,53,142,129,113},{238,53,99,87,73},{242,53,17,2,0},{246,53,91,52,46},{250,53,88,50,44},{10,58,83,46,43},{14,58,94,59,54},{18,58,54,26,20},{22,58,73,63,54},{30,58,146,134,117},{218,58,158,144,125},{222,58,211,197,179},{230,58,156,142,125},{238,58,106,94,80},{242,58,44,26,14},{246,58,102,65,58},{250,58,75,39,33},{10,63,95,54,51},{14,63,89,54,49},{18,63,48,20,14},{34,63,140,127,110},{38,63,148,135,118},{42,63,171,158,141},{46,63,165,154,136},{218,63,121,106,89},{222,63,145,131,113},{230,63,191,177,159},{234,63,134,120,103},{238,63,134,121,106},{242,63,24,5,0},{246,63,83,46,39},{250,63,99,63,57},{10,68,70,27,24},{14,68,110,75,70},{18,68,49,18,14},{26,68,120,110,97},{30,68,160,148,131},{38,68,194,182,165},{46,68,157,146,128},{218,68,142,127,109},{222,68,151,137,119},{234,68,154,140,123},{238,68,93,80,65},{242,68,18,2,0},{246,68,90,53,46},{250,68,78,42,36},{10,73,80,37,34},{14,73,105,70,65},{18,73,54,26,20},{34,73,189,176,159},{38,73,175,162,145},{42,73,149,136,119},{218,73,121,106,89},{222,73,180,166,148},{226,73,158,144,126},{230,73,184,173,154},{234,73,165,154,137},{242,73,21,4,0},{246,73,87,50,43},{250,73,101,65,59},{10,78,78,35,33},{14,78,91,54,50},{18,78,80,55,48},{22,78,89,80,71},{26,78,131,121,109},{34,78,203,190,173},{38,78,200,187,170},{46,78,147,134,117},{226,78,194,180,163},{230,78,203,192,174},{234,78,147,135,119},{238,78,115,105,89},{242,78,10,0,0},{246,78,84,47,40},{250,78,90,54,48},{10,83,81,40,37},{14,83,98,60,56},{18,83,56,31,25},{22,83,92,83,74},{26,83,136,126,114},{30,83,169,156,139},{34,83,221,208,191},{38,83,183,171,154},{42,83,206,193,176},{46,83,154,141,124},{218,83,174,160,143},{222,83,172,158,141},{226,83,221,207,190},{234,83,178,166,150},{238,83,125,115,100},{242,83,18,1,0},{246,83,94,57,50},{250,83,84,48,42}};
 bool resultLatched=false, countedByResult=false; long lastResultSeen=-1;
 bool ResultVisible(IntPtr h,PT pt,double sx,double sy){
 Rectangle a=new Rectangle(pt.X+(int)Math.Round(380*sx),pt.Y+(int)Math.Round(330*sy),Math.Max(1,(int)Math.Round(270*sx)),Math.Max(1,(int)Math.Round(110*sy)));
 if(Visible&&Bounds.IntersectsWith(a))return false;
 foreach(int x in new int[]{20,135,250}){PT q=new PT(){X=a.X+(int)(x*sx),Y=a.Y+(int)(55*sy)};if(GetAncestor(WindowFromPoint(q),2)!=h){battleInterrupted=true;return false;}}
 using(var raw=new Bitmap(a.Width,a.Height))using(var b=new Bitmap(270,110)){
 using(var g=Graphics.FromImage(raw))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 using(var g=Graphics.FromImage(b)){g.InterpolationMode=sx>1.05?InterpolationMode.Bilinear:InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(raw,new Rectangle(0,0,270,110));}
 return MatchesResult(b);
 }}
 static bool MatchesResult(Bitmap b){
 int hits=0;for(int i=0;i<ResultSamples.GetLength(0);i++){Color c=b.GetPixel(ResultSamples[i,0],ResultSamples[i,1]);int d=Math.Abs(c.R-ResultSamples[i,2])+Math.Abs(c.G-ResultSamples[i,3])+Math.Abs(c.B-ResultSamples[i,4]);if(d<100)hits++;}
 return hits>=ResultSamples.GetLength(0)*0.82;
 }
 void ObserveCombatFrame(bool clock,bool result){
  // A stopped timer must not record a result without a confirmed restart.
  if(!huntTime.IsRunning && (paused||huntStarted)){
   if(!ResumeOnClock(clock,result,uptime.ElapsedMilliseconds))return;
  }
  ObserveBattleClock(clock,false,result);
  if(clock&&!result){
   if(huntClockFrames<3)huntClockFrames++;
   if(huntClockFrames>=3&&!pendingBattle&&!countedByResult){
    pendingBattle=true;BeginHunt();
   }
  }else huntClockFrames=0;
  if(pendingBattle||result||huntClockFrames>=3)ObserveGauge(false);
  else missingTime.Reset();
  if(!result)combatDuration.Sample(uptime.ElapsedMilliseconds,clock&&!resultLatched,pendingBattle&&huntTime.IsRunning,false);
 }
 bool ResumeOnClock(bool clock,bool result,long now){
  if(result){pauseWaitForEnd=false;ResetResumeEvidence();return false;}
  if(!clock){
   if(clockObscured){ResetResumeEvidence();return false;}
   // Require a sustained visible gap before accepting a new fight if the
   // previous result and field were missed. A capture stall is not a gap.
   if(pauseWaitForEnd){
    if(quietSince<0||now-lastQuietFrame>500)quietSince=now;
    lastQuietFrame=now;
    if(now-quietSince>=1500)pauseWaitForEnd=false;
   }
   return false;
  }
  quietSince=lastQuietFrame=-1;
  if(pauseWaitForEnd)return false;
  // Two hits in a short window tolerate intermittent misses at 100 ms polling.
  if(firstResumeClock<0||now-firstResumeClock>600){firstResumeClock=now;return false;}
  combatDuration.Sample(firstResumeClock,true,false,false);
  SetManualPause(false);
  countedByResult=resultLatched=battleInterrupted=false;
  battleStart=gaugeLostAt=-1;
  pendingBattle=true;
  BeginHunt();
  Log("Hunt resumed by confirmed battle clock");
  if(opacitySettings!=null)opacitySettings.Invalidate();
  return true;
 }
 void ObserveBattleClock(bool clock,bool field,bool result){
 if(field||result)combatDuration.Sample(uptime.ElapsedMilliseconds,false,false,true);
 lastObservedClock=clock;lastObservedResult=result;
 if(field){pauseWaitForEnd=false;ResetResumeEvidence();}
 if(paused)return;
 long now=uptime.ElapsedMilliseconds;
 if(field){huntClockFrames=0;gaugeLostAt=-1;battleStart=-1;battleInterrupted=false;resultLatched=false;return;}
 if(!result&&fieldSeen&&gaugeLostAt<0)gaugeLostAt=now;
 if(result){huntClockFrames=0;lastResultSeen=now;if(!resultLatched){resultLatched=true;if(battleStart>=0&&!battleInterrupted){double elapsed=(now-battleStart)/1000.0;totalBattleSeconds+=elapsed;measuredBattles++;Log("Battle measured: "+elapsed.ToString("F2")+"s; samples="+measuredBattles+"; count="+battles);}if(battleStart>=0&&!countedByResult&&!logicalBaseClient){battles++;countedByResult=true;pendingBattle=false;missingTime.Reset();idleSince=now;Log("Battle counted by result");}battleStart=-1;gaugeLostAt=-1;}return;}
 if(clock&&resultLatched&&lastResultSeen>=0&&now-lastResultSeen>1500){resultLatched=false;countedByResult=false;} if(clock&&!resultLatched){if(battleStart<0){battleStart=(gaugeLostAt>=0&&now-gaugeLostAt<=15000)?gaugeLostAt:now;Log("Battle start: backfill="+(now-battleStart)+"ms");battleInterrupted=false;countedByResult=false;}}
 }
 void PauseHunt(){combatDuration.Stop();ResetResumeEvidence();huntTime.Stop();idleSince=-1;SyncDropPause();}
 void BeginHunt(){huntStarted=true;huntTime.Start();idleSince=-1;SyncDropPause();}
 void UpdateHunt(){if(huntTime.IsRunning && idleSince>=0 && uptime.ElapsedMilliseconds-idleSince>=60000){PauseHunt();if(opacitySettings!=null)opacitySettings.Invalidate();}}
 string HuntText(){TimeSpan t=HuntElapsed;return string.Format("{0:00}:{1:00}:{2:00}",(long)t.TotalHours,t.Minutes,t.Seconds);}

 void InterruptCount(){lastObservedClock=lastObservedResult=false;huntClockFrames=0;gaugeLostAt=-1;countedByResult=false;lastResultSeen=-1;resultLatched=false;battleStart=-1;missingTime.Reset();pendingBattle=false;fieldSeen=false;PauseHunt();}
 // Unknown screen is not a battle. Keep the clock running for the normal grace period.
 void CaptureUnavailable(){combatDuration.Stop();huntClockFrames=0;gaugeLostAt=-1;ResetResumeEvidence();if(battleStart>=0)battleInterrupted=true;missingTime.Reset();fieldSeen=false;if(huntTime.IsRunning && idleSince<0)idleSince=uptime.ElapsedMilliseconds;RefreshOverlay();}
 void ObserveGauge(bool found){if(paused){fieldSeen=found;missingTime.Reset();return;}
 if(!found){if(pendingBattle){BeginHunt();return;}if(fieldSeen){if(!missingTime.IsRunning)missingTime.Start();if(missingTime.ElapsedMilliseconds>=1000){pendingBattle=true;BeginHunt();}}return;}
 if(pendingBattle || (fieldSeen && missingTime.IsRunning && missingTime.ElapsedMilliseconds>=1000)){if(!countedByResult)battles++;if(!pendingBattle)BeginHunt();pendingBattle=false;if(huntTime.IsRunning)idleSince=uptime.ElapsedMilliseconds;}
 missingTime.Reset();fieldSeen=true;countedByResult=false;
 }
 static void Log(string message){try{string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CUCKOO","Logs");Directory.CreateDirectory(folder);File.AppendAllText(Path.Combine(folder,"runtime.log"),DateTime.Now.ToString("s")+" "+message+Environment.NewLine);}catch{}}
 const string LoginKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string LoginName="CUCKOO";
 const string LoginArgument="--startup";
 bool loginEnabled;
 static string LoginCommand(string path){
  string command="\""+path+"\" "+LoginArgument;
  if(command.Length>260)throw new IOException("실행 파일 경로가 너무 깁니다.");
  return command;
 }
 static bool OwnLogin(string value){
  return value!=null && value.StartsWith("\"",StringComparison.Ordinal) &&
   value.EndsWith(".exe\" "+LoginArgument,StringComparison.OrdinalIgnoreCase);
 }
 static void SetLogin(Microsoft.Win32.RegistryKey key,string path,bool enable){
  object old=key.GetValue(LoginName);
  if(old!=null&&!OwnLogin(old as string))throw new IOException("같은 이름의 시작 프로그램이 이미 있습니다.");
  if(enable)key.SetValue(LoginName,LoginCommand(path),Microsoft.Win32.RegistryValueKind.String);
  else key.DeleteValue(LoginName,false);
  if(enable ? !String.Equals(key.GetValue(LoginName) as string,LoginCommand(path),StringComparison.OrdinalIgnoreCase):key.GetValue(LoginName)!=null)
   throw new IOException("시작 프로그램 등록 상태를 확인할 수 없습니다.");
 }
 void ReadLogin(bool repair){
  try{
   string entry;
   using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(LoginKey))
    entry=key==null?null:key.GetValue(LoginName) as string;
   loginEnabled=OwnLogin(entry);
   if(repair && loginEnabled && !String.Equals(entry,LoginCommand(Application.ExecutablePath),StringComparison.OrdinalIgnoreCase)
     && !File.Exists(entry.Split('"')[1]))ChangeLogin(true);
  }catch(Exception ex){Log("Startup check: "+ex.Message);}
 }
 void ChangeLogin(bool enable){
  try{
   using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LoginKey))
    SetLogin(key,Application.ExecutablePath,enable);
   loginEnabled=enable;
  }catch(Exception ex){
   ReadLogin(false);
   Log("Startup setting: "+ex.Message);
   MessageBox.Show("자동 실행 설정을 변경하지 못했습니다.\n"+ex.Message,"CUCKOO");
  }
 }
 static bool IsLoginLaunch(string[] args){
  return args.Length==1 && args[0]==LoginArgument;
 }
 static string ElevationArguments(string[] args){
  if(IsLoginLaunch(args))return LoginArgument+" --elevated";
  return args.Length==0?"--interactive":null;
 }
 static bool IsAdministrator(){
  using(var id=System.Security.Principal.WindowsIdentity.GetCurrent()){
   return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
  }
 }
 static bool StartElevated(string[] args){
  bool login=IsLoginLaunch(args);
  if(login){
   System.Threading.Thread.Sleep(10000);
   // A manual launch during the login delay should not trigger a second prompt.
   System.Threading.Mutex existing;
   try{
    if(System.Threading.Mutex.TryOpenExisting(@"Local\CEX_Overlay",out existing)){
     existing.Dispose();return true;
    }
   }catch(UnauthorizedAccessException){return true;}
  }
  string next=ElevationArguments(args);
  if(next==null){
   if(args.Length>0 && args[0]==LoginArgument)
    return args.Length!=2 || args[1]!="--elevated" || !IsAdministrator();
   return false;
  }
  if(IsAdministrator())return false;
  try{
   using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,next){UseShellExecute=true,Verb="runas"})){
    if(child==null)throw new InvalidOperationException("관리자 권한 실행에 실패했습니다.");
   }
  }catch(System.ComponentModel.Win32Exception ex){
   if(ex.NativeErrorCode!=1223)throw;
   Log("Elevation cancelled login="+login);
  }
  return true;
 }
 [STAThread] public static void Main(string[] args){if(CexUpdate.Apply(args))return;try{if(StartElevated(args))return;using(var mutex=new System.Threading.Mutex(false,"Local\\CEX_Overlay")){if(!mutex.WaitOne(0))return; try{Log("CUCKOO version="+CexUpdate.CurrentVersion+" login="+(args.Length>0&&args[0]==LoginArgument)+" admin="+IsAdministrator());MigrateSettings();CexUpdate.Cleanup(args);PreparePackage();EnableDpiAwareness();Application.EnableVisualStyles();Application.Run(new CEX());}finally{mutex.ReleaseMutex();}}}catch(Exception ex){Log(ex.ToString());MessageBox.Show(ex.Message,"CUCKOO startup error");}}
 public CEX(){Text="CUCKOO v"+CexUpdate.CurrentVersion;TopMost=true;ShowInTaskbar=false;Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ClientSize=new Size(1024,98);BackColor=Color.FromArgb(32,32,32);DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
 ResizeOverlay(Width, GetScale(IntPtr.Zero));
 LoadOpacity();LoadPrefs();
 tray=new NotifyIcon();tray.Icon=Icon;tray.Text="CUCKOO v"+CexUpdate.CurrentVersion;tray.Visible=true;
 tray.MouseUp+=(a,b)=>{if(b.Button==MouseButtons.Right)OpenTray();};
 tray.MouseDoubleClick+=(a,b)=>{if(b.Button==MouseButtons.Left)OpenOpacitySettings();};
 ReadLogin(Array.IndexOf(Environment.GetCommandLineArgs(),LoginArgument)<0);LoadExtra();StartDrop();RestoreUpdate();keyTimer.Interval=25;keyTimer.Tick+=(s,e)=>{try{PollKeys();}catch(Exception ex){Log(ex.Message);}};timer.Interval=100;timer.Tick+=(s,e)=>Tick();timer.Start();Shown+=(s,e)=>{Tick();var a=Environment.GetCommandLineArgs();if(a.Length>1&&a[1]=="--updated")CexUpdate.CleanupBackup();StartUpdateCheck();};}

 int opacityPercent=100;
 Form opacitySettings;
 static string OpacityPath(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CUCKOO","opacity.txt");}
 void LoadOpacity(){try{int v;if(File.Exists(OpacityPath())&&int.TryParse(File.ReadAllText(OpacityPath()),out v))opacityPercent=Math.Max(20,Math.Min(100,v));}catch(Exception ex){Log(ex.Message);}ApplyOverlayOpacity();}
 void SetOpacityPercent(int v){opacityPercent=Math.Max(20,Math.Min(100,v));ApplyOverlayOpacity();try{string path=OpacityPath();Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,opacityPercent.ToString());}catch(Exception ex){Log(ex.Message);}}
 [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
 [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
 void ApplyOverlayOpacity(){Opacity=opacityPercent/100.0;if(IsHandleCreated)EnsureClickThrough();}
 void EnsureClickThrough(){int style=GetWindowLong(Handle,-20);SetWindowLong(Handle,-20,(style|0x00080000)&~0x00000020 | (CanMove?0:0x00000020));SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(opacityPercent*255.0/100.0),2);}
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);registeredKey=registeredPauseKey=Keys.None;cycleRegistered=pauseRegistered=false;EnsureClickThrough();}
 void OpenOpacitySettings(){
 if(opacitySettings!=null&&!opacitySettings.IsDisposed){opacitySettings.Activate();return;}
 var f=new SettingsWindow(this);opacitySettings=f;f.FormClosed+=(a,b)=>{opacitySettings=null;EnsureClickThrough();};f.Show();EnsureClickThrough();
 }

 static readonly string[] MetricNames={"포만감","사냥 시간","평균 전투 시간","전투 횟수","누적 금액","시간당 금액","주막 임무","드랍 수량"};
 const int DropMetric=7;
 const string DefaultOrder="01237456";
 string metricOrder=DefaultOrder;
 bool showDropKinds=false;
 string dropCountText="0개", dropKindsText="0종", dropSummary="0개 · 0종";
 string DropText(bool kinds){return kinds?dropSummary:dropCountText;}
 void SetDrops(DropState state){
  long quantity=0;
  if(state.items!=null)foreach(var item in state.items)quantity+=item.quantity;
  dropCountText=quantity.ToString("N0")+"개";
  dropKindsText=(state.items==null?0:state.items.Length)+"종";
  dropSummary=dropCountText+" · "+dropKindsText;
  dropState=state;
  dropTotal=state.total;
 }
 bool innAlerts=true;
 InnTimer inn;
 readonly InnReader innReader=new InnReader();
 byte[] innPixels;
 long nextInnProbe, nextInnPoll;
 string innText="--:--:--";
 const string InnComplete="주막 임무 완료";
 bool InnBannerVisible(){
  return innAlerts && inn!=null && inn.ShowBanner(uptime.ElapsedMilliseconds);
 }
 void PollInn(){
  long now=uptime.ElapsedMilliseconds;
  if(now<nextInnPoll)return;
  nextInnPoll=now+250;
  try{
   if(inn==null)inn=new InnTimer(DataFile("inn-timer.txt"),InnTimer.IsUpdateRestart(Environment.GetCommandLineArgs()));
   DateTime utc=DateTime.UtcNow;
   inn.Poll(utc,innAlerts,delegate{
    inn.StartBanner(now);
    Invalidate();
    try{tray.ShowBalloonTip(5000,"CUCKOO",InnComplete,ToolTipIcon.Info);}
    catch(Exception ex){Log("Inn tray notification: "+ex.Message);}
   });
   innText=inn.Text(utc);
  }catch(Exception ex){nextInnPoll=now+10000;Log("Inn timer: "+ex.Message);}
 }
 static Bitmap InnRegion(PT pt,RECT r,int x,int y,int width,int height){
  int w=(int)Math.Round(width*r.R/1024.0),h=(int)Math.Round(height*r.B/768.0);
  using(var src=new Bitmap(w,h)){
   using(var g=Graphics.FromImage(src))g.CopyFromScreen(pt.X+(int)Math.Round(x*r.R/1024.0),pt.Y+(int)Math.Round(y*r.B/768.0),0,0,src.Size);
   if(w==width && h==height)return (Bitmap)src.Clone();
   return new Bitmap(src,width,height);
  }
 }
 void ScanInn(IntPtr h,PT pt,RECT r){
  long now=uptime.ElapsedMilliseconds;
  if(now<nextInnProbe || inn==null)return;
  nextInnProbe=now+400;
  if(GetForegroundWindow()!=h){innReader.Reset();return;}
  try{
   // Only copy the full panel when its white title on a red strip is present.
   using(var probe=InnRegion(pt,r,656,100,80,16)){
    int red=0,white=0;
    for(int y=0;y<16;y+=2)for(int x=0;x<80;x+=2){
     var c=probe.GetPixel(x,y);
     if(c.R-c.G>55)red++;
     if(c.G>150 && c.B>150)white++;
    }
    if(red<65 || white<15){innReader.Reset();return;}
   }
   nextInnProbe=now+160;
   if(innPixels==null)innPixels=new byte[704*448*4];
   using(var b=InnRegion(pt,r,160,96,704,448)){
    var data=b.LockBits(new Rectangle(0,0,704,448),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    try{Marshal.Copy(data.Scan0,innPixels,0,innPixels.Length);}finally{b.UnlockBits(data);}
   }
   int result=innReader.Read(innPixels,now);
   if(result!=InnReader.Ignore)inn.Observe(result,DateTime.UtcNow);
  }catch(Exception ex){innReader.Reset();nextInnProbe=now+5000;Log("Inn capture: "+ex.Message);}
 }
 int displayMask=255; bool hideInactive=true; int positionMode; Point freePosition; bool freeSaved, moving; Point dragOffset;
 bool CanMove {get{return positionMode==2&&opacitySettings!=null&&!opacitySettings.IsDisposed;}}
 Color Gold(){return Color.FromArgb(239,203,131);}
 string PrefPath(){return Path.Combine(Path.GetDirectoryName(OpacityPath()),"ui.txt");}
 static bool ValidOrder(string order,string ids){
  return order.Length==ids.Length && Array.TrueForAll(ids.ToCharArray(),ch=>order.IndexOf(ch)>=0);
 }
 void ParsePrefs(string data){
  var p=data.Split(',');
  positionMode=int.Parse(p[1]);freeSaved=bool.Parse(p[2]);
  freePosition=new Point(int.Parse(p[3]),int.Parse(p[4]));
  if(p.Length>5)hideInactive=p[5]!="0";
  // Keep the original bit assignments. Older orders lack the new quantity slot.
  bool legacy=p.Length<8 || p[7].Length==7;
  int mask;
  if(p.Length>6 && int.TryParse(p[6],out mask) && mask>0 && mask<=(legacy?127:255)){
   if(p.Length<8)mask|=64;
   displayMask=legacy?mask|(1<<DropMetric):mask;
  }
  if(p.Length>7){
   string order=p[7];
   if(ValidOrder(order,"0123456"))order=order.Insert(order.IndexOf('4'),"7");
   metricOrder=ValidOrder(order,DefaultOrder)?order:DefaultOrder;
  }
  if(p.Length>8)innAlerts=p[8]!="0";
  showDropKinds=p.Length>=10 && p[9]=="1";
  battleOnly=p.Length>10 && p[10]=="1";
  deleteOnExit=p.Length>11 && p[11]=="1";
 }
 string FormatPrefs(){
  return "0,"+positionMode+","+freeSaved+","+freePosition.X+","+freePosition.Y+","+(hideInactive?"1":"0")+","+displayMask+","+metricOrder+","+(innAlerts?"1":"0")+","+(showDropKinds?"1":"0")+(deleteOnExit?(battleOnly?",1,1":",0,1"):(battleOnly?",1":""));
 }
 void LoadPrefs(){try{ParsePrefs(File.ReadAllText(PrefPath()));}catch{}if(positionMode!=0&&positionMode!=2)positionMode=0;Invalidate();}
 bool SavePrefs(){
  try{WriteAtomic(PrefPath(),FormatPrefs(),null);return true;}
  catch(Exception e){Log("Preferences: "+e.Message);return false;}
 }
 void ToggleClearOnExit(){
  deleteOnExit=!deleteOnExit;
  if(!SavePrefs()){
   deleteOnExit=!deleteOnExit;
   MessageBox.Show("설정을 저장하지 못해 변경을 취소했습니다.","CUCKOO");
  }
 }

 protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(CanMove&&e.Button==MouseButtons.Left){moving=true;dragOffset=e.Location;Capture=true;}}
 protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(moving&&CanMove){freePosition=new Point(Cursor.Position.X-dragOffset.X,Cursor.Position.Y-dragOffset.Y);freeSaved=true;Location=freePosition;}}
 protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(moving){moving=false;Capture=false;SavePrefs();}}

 Form trayPopup;
 void OpenTray(){if(trayPopup!=null&&!trayPopup.IsDisposed){trayPopup.Close();return;}var f=new TrayPopup(this);trayPopup=f;f.FormClosed+=(a,b)=>trayPopup=null;f.Show();f.Activate();}
 void ResetRecords(){if(AskReset()){if(!ClearHistory(HistoryPath(),UpdateStatePath())){MessageBox.Show("사냥 기록을 삭제할 수 없어 초기화를 취소했습니다.","CUCKOO");return;}StopDrop();SetManualPause(false);InterruptCount();ResetClocks();priorDrop=new DropState();huntStarted=false;battles=0;measuredBattles=0;totalBattleSeconds=0;StartDrop();Invalidate();}}
 void TrayAction(int k){if(k==0){overlayEnabled=!overlayEnabled;if(!overlayEnabled)Hide();else Tick();}else if(k==1)OpenOpacitySettings();else if(k==2){userExit=true;quitting=true;Close();}}
 class Painted:Form{
 protected float scale; protected CEX owner;
 protected Color Ink{get{return Color.FromArgb(240,242,245);}}
 protected Color Muted{get{return Color.FromArgb(166,172,181);}}
 protected Color PanelColor{get{return Color.FromArgb(39,42,48);}}
 protected Color Accent{get{return Color.FromArgb(133,223,155);}}
 protected Color Selected{get{return Color.FromArgb(52,75,60);}}
 protected Painted(CEX o,int w,int h){owner=o;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;KeyPreview=true;var work=Screen.FromPoint(Cursor.Position).WorkingArea;scale=Math.Min(GetScale(o.Handle),Math.Min((work.Width-16f)/w,(work.Height-16f)/h));ClientSize=new Size((int)(w*scale),(int)(h*scale));Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);using(var p=Rounded(ClientRectangle,Math.Max(4,(int)(24*scale))))Region=new Region(p);}
 protected void Setup(Graphics g){g.Clear(Color.FromArgb(25,27,31));g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;}
 protected void Fill(Graphics g,Rectangle r,Color c,int d=12){using(var p=Rounded(r,d))using(var b=new SolidBrush(c))g.FillPath(b,p);}
 protected void Txt(Graphics g,string t,float size,Color c,float x,float y,bool bold=false){using(var f=new Font("Malgun Gothic",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush(c))g.DrawString(t,f,b,x,y);}
 protected void RightText(Graphics g,string t,float size,Color c,int x,int y,bool bold=false){using(var f=new Font("Malgun Gothic",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush(c))DrawRight(g,t,f,b,x,y);}
 protected void Center(Graphics g,string t,Rectangle r,Color c,float size=15){using(var f=new Font("Malgun Gothic",size,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(c))using(var fmt=new StringFormat(){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(t,f,b,r,fmt);}
 protected void Line(Graphics g,int y,int x=24,int right=496){using(var p=new Pen(PanelColor))g.DrawLine(p,x,y,right,y);}
 protected Point Logical(Point p){return new Point((int)(p.X/scale),(int)(p.Y/scale));}
 protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Escape)Close();}
 }
 bool AskReset(){using(var f=new ResetWindow(this))return f.ShowDialog(opacitySettings)==DialogResult.OK;}
 class ResetWindow:Painted{
 public ResetWindow(CEX o):base(o,360,340){Text="기록 초기화";}
 protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Setup(g);Fill(g,new Rectangle(20,20,44,44),Color.FromArgb(100,48,52));Center(g,"!",new Rectangle(20,20,44,44),Color.White,24);Txt(g,"기록 초기화",22,Ink,76,25,true);Txt(g,"사냥 및 상재 기록을 초기화할까요?",16,Ink,20,82,true);Fill(g,new Rectangle(20,116,320,142),PanelColor);string[] a={"사냥 시간 · 평균 전투 시간","전투 횟수","누적 및 시간당 금액","획득 아이템 기록"};for(int i=0;i<a.Length;i++)Txt(g,a[i],14,Ink,34,128+i*29);Txt(g,"포만감 및 설정은 유지됩니다.",13,Muted,20,268);Fill(g,new Rectangle(20,298,154,32),PanelColor);Fill(g,new Rectangle(186,298,154,32),Color.FromArgb(168,62,69));Center(g,"취소",new Rectangle(20,298,154,32),Ink);Center(g,"초기화",new Rectangle(186,298,154,32),Color.White);}
 protected override void OnMouseUp(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;var p=Logical(e.Location);if(new Rectangle(20,298,154,32).Contains(p)){DialogResult=DialogResult.Cancel;Close();}else if(new Rectangle(186,298,154,32).Contains(p)){DialogResult=DialogResult.OK;Close();}}
 }
 class TrayPopup:Painted{
 int hover=-1,pressed=-1;
 public TrayPopup(CEX o):base(o,260,259){var w=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(Math.Max(w.Left,Math.Min(Cursor.Position.X-Width,w.Right-Width)),Math.Max(w.Top,Math.Min(Cursor.Position.Y-Height,w.Bottom-Height)));}
 Rectangle Item(int i){return new Rectangle(8,i==2?195:76+i*53,244,48);}
 int Hit(Point p){p=Logical(p);for(int i=0;i<3;i++)if(Item(i).Contains(p))return i;return -1;}
 protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Setup(g);Txt(g,"CUCKOO",16,Ink,20,23,true);RightText(g,"v"+CexUpdate.CurrentVersion,12,Muted,240,25);Line(g,66,8,252);Line(g,186,8,252);
 string[] labels={owner.overlayEnabled?"오버레이 숨기기":"오버레이 표시","설정 · 드랍기록","CUCKOO 완전 종료"};
 for(int i=0;i<3;i++){var r=Item(i);Color itemInk=i==2?Color.FromArgb(239,119,119):Ink;if(hover==i)Fill(g,r,i==2?Color.FromArgb(65,40,44):PanelColor);int y=r.Y+24;using(var p=new Pen(itemInk,1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;
 if(i==0){g.DrawEllipse(p,20,y-6,16,12);g.DrawEllipse(p,25,y-3,6,6);if(owner.overlayEnabled)g.DrawLine(p,19,y-9,37,y+9);}
 else if(i==1){g.DrawEllipse(p,20,y-8,16,16);g.DrawEllipse(p,25,y-3,6,6);for(int k=0;k<8;k++){double t=k*Math.PI/4;g.DrawLine(p,28+(float)Math.Cos(t)*8,y+(float)Math.Sin(t)*8,28+(float)Math.Cos(t)*10,y+(float)Math.Sin(t)*10);}}

 else{g.DrawArc(p,20,y-8,16,16,-55,290);g.DrawLine(p,28,y-10,28,y-1);}}Txt(g,labels[i],16,itemInk,48,y-11);}
 }
 protected override void OnMouseMove(MouseEventArgs e){hover=Hit(e.Location);Cursor=hover>=0?Cursors.Hand:Cursors.Default;Invalidate();}
 protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();}
 protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){pressed=Hit(e.Location);Capture=true;}}
 protected override void OnMouseUp(MouseEventArgs e){int i=Hit(e.Location);bool run=e.Button==MouseButtons.Left&&i>=0&&i==pressed;pressed=-1;Capture=false;if(run)BeginInvoke(new Action(delegate{Close();owner.TrayAction(i);}));}
 protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e);Close();}
 }
 class SettingsWindow:Painted{
 protected new Color Muted{get{return Color.FromArgb(202,207,215);}}
 protected new void Txt(Graphics g,string t,float size,Color c,float x,float y,bool bold=false){base.Txt(g,t,size<=14?size+1:size,c,x,y,true);}
 protected new void RightText(Graphics g,string t,float size,Color c,int x,int y,bool bold=false){base.RightText(g,t,size<=14?size+1:size,c,x,y,true);}

 int tab=0,sort=0,scroll=0;TextBox search;System.Collections.Generic.List<string> shownPrices=new System.Collections.Generic.List<string>();System.Collections.Generic.Dictionary<Rectangle,DropItem> editHits=new System.Collections.Generic.Dictionary<Rectangle,DropItem>();bool dragging=false,closePressed=false,resetPressed=false,eyePressed=false,windowDrag=false;Point windowOffset;Timer refresh=new Timer();ToolTip resetTip=new ToolTip();int tipShown=0;
 System.Collections.Generic.Dictionary<string,string> paths=new System.Collections.Generic.Dictionary<string,string>();
 System.Collections.Generic.Dictionary<string,Image> images=new System.Collections.Generic.Dictionary<string,Image>();
 public SettingsWindow(CEX o):base(o,520,812){Text="CUCKOO 설정";o.ReadLogin(false);Icon=o.Icon;search=new TextBox{Visible=false,Bounds=new Rectangle((int)(24*scale),(int)(150*scale),(int)(472*scale),(int)(32*scale)),Font=new Font("Malgun Gothic",14,FontStyle.Bold)};Controls.Add(search);search.TextChanged+=(a,b)=>{scroll=0;Invalidate();};try{var p=File.ReadAllText(SettingsPos()).Split(',');var loc=new Point(int.Parse(p[0]),int.Parse(p[1]));var w=Screen.FromPoint(loc).WorkingArea;Location=new Point(Math.Max(w.Left,Math.Min(loc.X,w.Right-Width)),Math.Max(w.Top,Math.Min(loc.Y,w.Bottom-Height)));}catch{}try{foreach(string l in File.ReadAllLines(Path.Combine(CEX.PackageRoot,"thumbs","index.tsv"))){var p=l.Split('\t');if(p.Length==2)paths[Norm(p[0])]=p[1];}}catch{}refresh.Interval=1000;refresh.Tick+=(a,b)=>{Invalidate();};refresh.Start();FormClosed+=(a,b)=>{try{File.WriteAllText(SettingsPos(),Location.X+","+Location.Y);}catch{}refresh.Dispose();resetTip.Dispose();foreach(var im in images.Values)im.Dispose();};}
 static string Norm(string n){return System.Text.RegularExpressions.Regex.Replace(n.Normalize(System.Text.NormalizationForm.FormKC),@"\s+","");}
 string SettingsPos(){return Path.Combine(Path.GetDirectoryName(owner.PrefPath()),"settings-position.txt");}
 Image Img(string name){string p;Image im;if(!paths.TryGetValue(Norm(name),out p)){foreach(string suffix in new[]{"(土)","(水)","(火)","(風)","(雷)"})if(paths.TryGetValue(Norm(name)+suffix,out p))break;if(p==null)return null;}if(images.TryGetValue(p,out im))return im;try{using(var src=Image.FromFile(Path.Combine(CEX.PackageRoot,"thumbs",p)))im=new Bitmap(src);images[p]=im;return im;}catch{return null;}}
 void Section(Graphics g,int y,int h,string title){Fill(g,new Rectangle(24,y,472,h),Color.FromArgb(30,33,37),12);Fill(g,new Rectangle(32,y+10,4,17),Accent,4);Txt(g,title,16,Ink,43,y+7,true);}
 void Choice(Graphics g,Rectangle r,string t,bool sel){Fill(g,r,sel?Selected:PanelColor);Center(g,t,r,sel?Accent:Ink);}
 protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Setup(g);Fill(g,new Rectangle(24,22,46,46),Selected);using(var p=new Pen(Accent,2)){for(int i=0;i<3;i++){int y=34+i*10;g.DrawLine(p,35,y,59,y);g.DrawEllipse(p,39+i%2*9,y-3,6,6);}}Txt(g,"CUCKOO 설정",22,Ink,82,21,true);Txt(g,"v"+CexUpdate.CurrentVersion,13,Muted,83,50);using(var p=new Pen(owner.overlayEnabled?Accent:Muted,1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawEllipse(p,386,32,22,14);g.DrawEllipse(p,394,36,6,6);if(!owner.overlayEnabled)g.DrawLine(p,385,29,409,49);}using(var p=new Pen(Color.FromArgb(224,119,119),1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawLine(p,431,32,449,32);g.DrawLine(p,437,29,443,29);g.DrawRectangle(p,434,32,12,15);g.DrawLine(p,438,36,438,43);g.DrawLine(p,442,36,442,43);}using(var p=new Pen(Muted,2)){g.DrawLine(p,478,32,490,44);g.DrawLine(p,490,32,478,44);}
 using(var pen=new Pen(Muted,1.6f)){g.DrawRectangle(pen,298,32,23,15);for(int i=0;i<4;i++)g.DrawLine(pen,302+i*5,36,302+i*5,39);g.DrawLine(pen,303,43,316,43);}using(var b=new SolidBrush(owner.MeasurementPaused()?owner.Gold():Accent)){if(owner.MeasurementPaused()){g.FillRectangle(b,342,30,5,19);g.FillRectangle(b,351,30,5,19);}else g.FillPolygon(b,new[]{new Point(342,29),new Point(342,49),new Point(358,39)});}
 Choice(g,new Rectangle(24,88,150,42),"일반 설정",tab==0);Choice(g,new Rectangle(185,88,150,42),"드랍 기록",tab==1);Choice(g,new Rectangle(346,88,150,42),"가격 설정",tab==2);
 editHits.Clear();if(tab==2){shownPrices.Clear();foreach(var n in owner.catalog.Keys)if(Norm(n).IndexOf(Norm(search.Text),StringComparison.OrdinalIgnoreCase)>=0)shownPrices.Add(n);shownPrices.Sort();scroll=Math.Max(0,Math.Min(scroll,Math.Max(0,shownPrices.Count*64-512)));var st=g.Save();g.SetClip(new Rectangle(24,200,472,512));int y=200-scroll;foreach(var n in shownPrices){if(y+60>200&&y<712){long v;bool c=owner.prices.TryGetValue(n,out v);if(!c)v=owner.catalog[n];Fill(g,new Rectangle(24,y,472,60),PanelColor);Txt(g,n,15,Ink,36,y+5,true);Txt(g,"단가 "+v.ToString("N0")+"냥",13,c?Accent:Muted,36,y+30);RightText(g,"✎",20,c?Accent:Muted,480,y+15);editHits[new Rectangle(24,Math.Max(200,y),472,Math.Min(712,y+60)-Math.Max(200,y))]=new DropItem{name=n,quantity=1,subtotal=v};}y+=64;}g.Restore(st);Txt(g,"검색 결과 "+shownPrices.Count+"종",12,Muted,24,734);return;}
 if(tab==0){
 Section(g,144,132,"불투명도");RightText(g,owner.opacityPercent+"%",20,Accent,482,148,true);
 Fill(g,new Rectangle(36,185,448,7),PanelColor,7);int x=36+(owner.opacityPercent-20)*448/80;if(x>36)Fill(g,new Rectangle(36,185,x-36,7),Accent,7);using(var b=new SolidBrush(Accent))g.FillEllipse(b,x-8,180,16,16);
 for(int i=0;i<4;i++)Choice(g,new Rectangle(36+i*114,202,106,32),(40+i*20)+"%",owner.opacityPercent==40+i*20);
 Txt(g,"캡처: "+owner.CaptureMode(),12,Muted,36,244);RightText(g,"초기화",13,Ink,482,244);
 Section(g,284,78,"오버레이 위치");Choice(g,new Rectangle(36,318,218,32),"외부 상단 고정",owner.positionMode==0);Choice(g,new Rectangle(266,318,218,32),"자유 배치",owner.positionMode==2);
 Section(g,370,184,"오버레이 표시 항목");RightText(g,"드래그하여 순서 변경",12,Muted,480,379);
 for(int i=0;i<MetricNames.Length;i++){
  int id=owner.metricOrder[i]-48;
  Rectangle cell=MetricCell(i);
  int x0=cell.X,y0=cell.Y;
  bool on=(owner.displayMask&(1<<id))!=0;
  Fill(g,cell,i==overMetric||i==dragMetric?Selected:PanelColor,8);
  Fill(g,new Rectangle(x0+6,y0+7,16,16),on?Accent:Muted,4);
  if(on)Center(g,"✓",new Rectangle(x0+6,y0+7,16,16),Selected,13);
  else Fill(g,new Rectangle(x0+8,y0+9,12,12),PanelColor,3);
  Txt(g,MetricNames[id],12,Ink,x0+26,y0+6);
  using(var dots=new SolidBrush(Muted))for(int d=0;d<6;d++)g.FillEllipse(dots,x0+130+d%2*5,y0+9+d/2*5,2,2);
 }
 Txt(g,"드랍 수량 표시 방식",14,Ink,36,516,true);
 Choice(g,DropModeButton(false),"총 개수",!owner.showDropKinds);
 Choice(g,DropModeButton(true),"개수 + 종류",owner.showDropKinds);
 Section(g,562,242,"기타 설정");
 string[] other={"본클라 활성화","클라이언트 위치 자동 복원","비활성화 시 오버레이 자동 숨기기","백칠퀘 알림","주막 임무 알림","전투 시간만 집계","Windows 시작 시 자동 실행","쿠쿠 종료 시 사냥 기록 자동 삭제"};
 bool[] active={owner.cycleEnabled,owner.restoreEnabled,owner.hideInactive,owner.baekchilEnabled,owner.innAlerts,owner.battleOnly,owner.loginEnabled,owner.deleteOnExit};
 for(int i=0;i<other.Length;i++){
  var button=SettingButton(i);
  Txt(g,other[i],14,Ink,36,button.Y+2);
  Choice(g,button,active[i]?"ON":"OFF",active[i]);
 }
 Txt(g,"금·일 0시 또는 첫 실행",12,Muted,156,SettingButton(3).Y+3);
 if(owner.cycleEnabled)Choice(g,MainButton(),"바로 호출",false);
 Keys selectedCycleKey=owner.cycleKey;
 Choice(g,new Rectangle(410,593,74,24),selectedCycleKey==Keys.Oemtilde?"`":selectedCycleKey.ToString(),false);
 return;}
 var rows=new System.Collections.Generic.List<DropItem>(owner.dropState.items??new DropItem[0]);
 long shownTotal=owner.dropTotal,shownHourly=owner.hourly;
 string[] labels={"누적 금액","시간당 금액","획득 아이템","사냥 시간"};string[] vals={shownTotal.ToString("N0")+"냥",owner.hourlyMinute==0?"--":shownHourly.ToString("N0")+"냥",owner.DropText(true),owner.HuntText()};
 for(int i=0;i<4;i++){int x=24+i%2*242,y=148+i/2*90;Fill(g,new Rectangle(x,y,230,80),PanelColor);Txt(g,labels[i],14,Muted,x+14,y+10,true);Txt(g,vals[i],Math.Min(24,205f/Math.Max(1,vals[i].Length)*1.65f),(i<2||(i==3&&owner.ShowPausedTime()))?owner.Gold():Ink,x+12,y+36,true);}
 Txt(g,"시간당 금액 · 30초마다 갱신",13,Muted,24,334);Line(g,362);Txt(g,"획득 아이템",18,Ink,24,376,true);Txt(g,rows.Count+"종",13,Muted,132,380);string[] sorts={"가격순","수량순","이름순"};for(int i=0;i<3;i++)Choice(g,new Rectangle(280+i*73,372,70,32),sorts[i],sort==i);
 rows.Sort(delegate(DropItem a,DropItem b){return sort==2?String.Compare(a.name,b.name):sort==1?b.quantity.CompareTo(a.quantity):b.subtotal.CompareTo(a.subtotal);});
 scroll=Math.Max(0,Math.Min(scroll,Math.Max(0,rows.Count*112-302)));var state=g.Save();g.SetClip(new Rectangle(24,418,472,302));int yy=418-scroll;
 foreach(var r in rows){if(yy+104>=418&&yy<720){Fill(g,new Rectangle(24,yy,472,104),PanelColor);Fill(g,new Rectangle(36,yy+10,50,50),Selected);var im=Img(r.name);if(im!=null)g.DrawImage(im,new Rectangle(38,yy+12,46,46));Txt(g,r.name,16,Ink,98,yy+10,true);string unit="단가 "+(r.subtotal/Math.Max(1,r.quantity)).ToString("N0")+"냥";Color pc=owner.prices.ContainsKey(r.name)?Accent:Muted;Txt(g,unit,13,pc,98,yy+35);int px;using(var ff=new Font("Malgun Gothic",14,FontStyle.Bold,GraphicsUnit.Pixel))px=98+(int)g.MeasureString(unit,ff).Width+5;using(var pen=new Pen(pc,1.6f)){pen.LineJoin=LineJoin.Round;int py=yy+38;g.DrawPolygon(pen,new[]{new Point(px,py+14),new Point(px+1,py+9),new Point(px+10,py),new Point(px+14,py+4),new Point(px+5,py+13)});g.DrawLine(pen,px+7,py+3,px+11,py+7);g.DrawLine(pen,px+1,py+9,px+5,py+13);}if(yy+35>=418&&yy+55<=720)editHits[new Rectangle(px-4,yy+30,24,28)]=r;RightText(g,"×"+r.quantity,20,Ink,482,yy+17,true);Txt(g,"상재 합계",13,Muted,38,yy+76);RightText(g,r.subtotal.ToString("N0")+"냥",19,owner.Gold(),482,yy+70,true);}yy+=112;}
 g.Restore(state);if(rows.Count*112>302){int sh=Math.Max(18,302*302/(rows.Count*112));int sy=418+(302-sh)*scroll/(rows.Count*112-302);Fill(g,new Rectangle(501,418,5,302),PanelColor,4);Fill(g,new Rectangle(501,sy,5,sh),Muted,4);}if(rows.Count==0)Center(g,"아직 획득한 아이템이 없습니다.",new Rectangle(24,450,472,100),Muted);Txt(g,"드랍 기록 · "+(owner.MeasurementPaused()?"일시정지 ("+owner.hotkey+")":owner.dropWorker!=null&&!owner.dropWorker.HasExited?"인식 프로세스 실행 중":"인식 프로세스 중지"),12,Muted,24,734);
 }
 int dragMetric=-1,overMetric=-1;
 static Rectangle DropModeButton(bool kinds){return new Rectangle(kinds?352:220,510,128,32);}
 static Rectangle MetricCell(int i){return new Rectangle(36+i%3*151,404+i/3*34,144,30);}
 static Rectangle MainButton(){return new Rectangle(238,593,84,24);}
 static Rectangle SettingButton(int i){return new Rectangle(i==0?330:410,593+i*26,74,24);}
 static int MetricAt(Point pt){for(int i=0;i<MetricNames.Length;i++)if(MetricCell(i).Contains(pt))return i;return -1;}
 void Slide(int x){owner.SetOpacityPercent(Math.Max(20,Math.Min(100,((20+(int)Math.Round((x-36)*80.0/448)+2)/5)*5)));Invalidate();}
 protected override void OnMouseDown(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;Point p=Logical(e.Location);if(new Rectangle(464,16,40,48).Contains(p)){closePressed=true;Capture=true;return;}if(new Rectangle(420,16,40,48).Contains(p)){resetPressed=true;Capture=true;return;}if(new Rectangle(376,16,40,48).Contains(p)){eyePressed=true;Capture=true;return;}if(new Rectangle(288,16,40,48).Contains(p)){owner.AssignKey();Invalidate();return;}if(new Rectangle(332,16,40,48).Contains(p)){owner.TogglePause();Invalidate();return;}if(p.Y<80){windowDrag=true;windowOffset=e.Location;Capture=true;return;}if(p.Y>=88&&p.Y<=130){tab=p.X<180?0:p.X<340?1:2;scroll=0;search.Visible=tab==2;Invalidate();return;}foreach(var hit in editHits)if(hit.Key.Contains(p)){owner.EditPrice(hit.Value.name,hit.Value.subtotal/Math.Max(1,hit.Value.quantity));Invalidate();return;}if(tab==2)return;if(tab==1){if(p.Y>=372&&p.Y<=404&&p.X>=280){sort=Math.Min(2,(p.X-280)/73);scroll=0;Invalidate();}return;}
 if(p.Y>=176&&p.Y<202){dragging=true;Capture=true;Slide(p.X);return;}if(p.Y>=202&&p.Y<234&&p.X>=36&&p.X<484){owner.SetOpacityPercent(40+Math.Min(3,(p.X-36)/114)*20);}else if(p.Y>=236&&p.Y<=272&&p.X>420)owner.SetOpacityPercent(100);else if(p.Y>=318&&p.Y<=350&&p.X>=36&&p.X<484){int n=p.X<260?0:2;owner.positionMode=n;if(n==2){owner.freePosition=owner.Location;owner.freeSaved=true;}owner.EnsureClickThrough();owner.SavePrefs();owner.Tick();}else if(MetricAt(p)>=0){
  int index=MetricAt(p);
  if(p.X-MetricCell(index).X<25){
   int mask=owner.displayMask^(1<<(owner.metricOrder[index]-48));
   if(mask!=0){owner.displayMask=mask;owner.SavePrefs();owner.Invalidate();}
  }else{dragMetric=overMetric=index;Capture=true;}
 }else if(new Rectangle(410,593,74,24).Contains(p))owner.AssignKey(true);
 else if(DropModeButton(false).Contains(p)||DropModeButton(true).Contains(p)){
  owner.showDropKinds=DropModeButton(true).Contains(p);
  owner.SavePrefs();owner.Invalidate();
 }
 else if(MainButton().Contains(p)&&owner.cycleEnabled){
  owner.ResetCycle();owner.ActivateMainClient("button",0);
 }
 else if(SettingButton(0).Contains(p)){owner.ResetCycle();owner.cycleEnabled=!owner.cycleEnabled;owner.SaveMulti();}
 else if(SettingButton(1).Contains(p)){owner.restoreEnabled=!owner.restoreEnabled;owner.SaveMulti();}
 else if(SettingButton(2).Contains(p)){owner.hideInactive=!owner.hideInactive;owner.SavePrefs();owner.Tick();}
 else if(SettingButton(3).Contains(p))owner.ToggleBaekchil();
 else if(SettingButton(4).Contains(p)){owner.innAlerts=!owner.innAlerts;owner.SavePrefs();}
 else if(SettingButton(5).Contains(p)){owner.SelectBattleTime(!owner.battleOnly);owner.SavePrefs();owner.Invalidate();}
 else if(SettingButton(6).Contains(p))owner.ChangeLogin(!owner.loginEnabled);
 else if(SettingButton(7).Contains(p))owner.ToggleClearOnExit();
 Invalidate();}
 protected override void OnMouseMove(MouseEventArgs e){if(dragMetric>=0){overMetric=MetricAt(Logical(e.Location));Invalidate();return;}if(windowDrag){Location=new Point(Cursor.Position.X-windowOffset.X,Cursor.Position.Y-windowOffset.Y);}else if(dragging)Slide(Logical(e.Location).X);else{Point p=Logical(e.Location);int hit=new Rectangle(420,16,40,48).Contains(p)?1:new Rectangle(376,16,40,48).Contains(p)?2:0;if(hit!=tipShown){tipShown=hit;resetTip.Hide(this);if(hit!=0)resetTip.Show(hit==1?"사냥 및 상재 기록 초기화":owner.overlayEnabled?"오버레이 숨기기":"오버레이 표시",this,e.X,e.Y+18,1800);}Cursor=hit!=0?Cursors.Hand:Cursors.Default;}}
 protected override void OnMouseUp(MouseEventArgs e){
 if(dragMetric>=0){
  int dest=MetricAt(Logical(e.Location));
  if(dest>=0 && dest!=dragMetric){
   string order=owner.metricOrder;
   owner.metricOrder=order.Remove(dragMetric,1).Insert(dest,order.Substring(dragMetric,1));
   owner.SavePrefs();owner.Invalidate();
  }
  dragMetric=overMetric=-1;Capture=false;Invalidate();return;
 }
 bool close=closePressed&&new Rectangle(464,16,40,48).Contains(Logical(e.Location));bool reset=resetPressed&&new Rectangle(420,16,40,48).Contains(Logical(e.Location));bool eye=eyePressed&&new Rectangle(376,16,40,48).Contains(Logical(e.Location));eyePressed=false;closePressed=false;resetPressed=false;dragging=false;windowDrag=false;Capture=false;if(close)Close();else if(eye){owner.TrayAction(0);resetTip.Hide(this);tipShown=0;Invalidate();}else if(reset){owner.ResetRecords();scroll=0;Invalidate();}}
 protected override void OnMouseWheel(MouseEventArgs e){if(tab==1||tab==2){scroll=Math.Max(0,scroll-e.Delta/120*(tab==2?64:112));Invalidate();}}
 }
 float uiScale=1f;
 static void EnableDpiAwareness(){try{if(SetProcessDpiAwarenessContext(new IntPtr(-4)))return;}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}SetProcessDPIAware();}
 static float GetScale(IntPtr h){try{if(h!=IntPtr.Zero){uint dpi=GetDpiForWindow(h); // use monitor DPI even for DPI-unaware game windows
 IntPtr monitor=MonitorFromWindow(h,2);uint x,y;if(GetDpiForMonitor(monitor,0,out x,out y)==0 && x>0)return x/96f;if(dpi>0)return dpi/96f;}}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}using(Graphics g=Graphics.FromHwnd(IntPtr.Zero))return g.DpiX/96f;}
 static int OverlayHeight(float scale){return (int)Math.Ceiling(108*Math.Max(1f,Math.Min(4f,scale)));}
 void ResizeOverlay(int width,float scale){uiScale=Math.Max(1f,Math.Min(4f,scale));int height=OverlayHeight(uiScale);if(Width!=width||Height!=height||Region==null){ClientSize=new Size(width,height);using(var shape=Rounded(new Rectangle(0,0,Width,Height),(int)Math.Round(16*uiScale))){var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();}}}
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
 [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h,int type,out uint x,out uint y);
 static GraphicsPath Rounded(Rectangle r,int d){var p=new GraphicsPath();p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
 Color Tone(){return ratio<=.2?Color.FromArgb(255,98,98):ratio<=.5?Color.FromArgb(244,191,98):Color.FromArgb(133,223,155);}
 static System.Drawing.Text.PrivateFontCollection labelFonts=new System.Drawing.Text.PrivateFontCollection();
 static bool labelFontLoaded=false;
 static IntPtr labelMemory;
 static Font LabelFont(float size){
 if(!labelFontLoaded){labelFontLoaded=true;try{using(var st=typeof(CEX).Assembly.GetManifestResourceStream("CUCKOO.Pretendard.ttf"))using(var ms=new MemoryStream()){st.CopyTo(ms);byte[] bytes=ms.ToArray();labelMemory=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,labelMemory,bytes.Length);labelFonts.AddMemoryFont(labelMemory,bytes.Length);}}catch(Exception ex){Log("Label font: "+ex.Message);}}
 try{if(labelFonts.Families.Length>0)return new Font(labelFonts.Families[0],size,FontStyle.Regular,GraphicsUnit.Pixel);}catch{}
 return new Font("Malgun Gothic",size,FontStyle.Regular,GraphicsUnit.Pixel);}
 static Font FitLabel(Graphics g,string value,float width,float size){while(size>8){var f=LabelFont(size);if(g.MeasureString(value,f).Width<=width)return f;f.Dispose();size-=0.5f;}return LabelFont(8);}
 static Font FitFont(Graphics g,string value,float width,float size){while(size>8){var f=new Font("Malgun Gothic",size,FontStyle.Bold,GraphicsUnit.Pixel);if(g.MeasureString(value,f).Width<=width)return f;f.Dispose();size-=0.5f;}return new Font("Malgun Gothic",8,FontStyle.Bold,GraphicsUnit.Pixel);}
 static void DrawRight(Graphics g,string text,Font f,Brush b,int right,int y){using(var fmt=new StringFormat()){fmt.Alignment=StringAlignment.Far;g.DrawString(text,f,b,new PointF(right,y),fmt);}}
 void DrawDropMetric(Graphics g,float x,float width){
  using(var ink=new SolidBrush(Color.FromArgb(133,223,155)))
  using(var fmt=new StringFormat(StringFormatFlags.NoWrap)){
   fmt.Alignment=StringAlignment.Center;
   string text=DropText(showDropKinds);
   using(var value=FitFont(g,text,width-8,25)){
    bool stack=showDropKinds && value.Size<14;
    if(stack)fmt.LineAlignment=StringAlignment.Center;
    using(var label=FitLabel(g,MetricNames[DropMetric],width-6,stack?13:16))
     g.DrawString(MetricNames[DropMetric],label,Brushes.White,new RectangleF(x,stack?14:16,width,stack?17:23),fmt);
    if(!stack)g.DrawString(text,value,ink,new RectangleF(x,39,width,35),fmt);
    else{
     using(var amount=FitFont(g,dropCountText,width-8,16))
      g.DrawString(dropCountText,amount,ink,new RectangleF(x,30,width,23),fmt);
     using(var types=FitLabel(g,dropKindsText,width-8,13))
      g.DrawString(dropKindsText,types,Brushes.White,new RectangleF(x,53,width,17),fmt);
    }
   }
  }
 }
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(uiScale,uiScale);int logicalWidth=(int)Math.Floor(ClientSize.Width/uiScale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
 using(var vf=LabelFont(14))using(var vb=new SolidBrush(Color.FromArgb(220,224,230)))g.DrawString("v"+CexUpdate.CurrentVersion,vf,vb,12,2);
 if(InnBannerVisible()){
  var banner=new Rectangle((logicalWidth-186)/2,1,186,23);
  using(var shape=Rounded(banner,10))
  using(var bg=new SolidBrush(Gold()))
  using(var font=LabelFont(16))
  using(var fmt=new StringFormat()){
   fmt.Alignment=fmt.LineAlignment=StringAlignment.Center;
   g.FillPath(bg,shape);
   g.DrawString(InnComplete,font,Brushes.Black,banner,fmt);
  }
  // Keep labels, values and gauge visible within the existing 108px overlay.
  g.TranslateTransform(0,9);
 }
 Color tone=hasValue?Tone():Color.FromArgb(180,184,190);
 string[] labels=MetricNames;
 string[] vals={hasValue?Math.Round(ratio*4000).ToString("N0"):"--",HuntText(),AverageText(),battles.ToString("N0")+"회",Money(dropTotal),hourlyMinute==0?"--":Money(hourly),innText};
 int count=0;for(int i=0;i<MetricNames.Length;i++)if((displayMask&(1<<i))!=0)count++;int col=0;foreach(char id in metricOrder){int i=id-48;if((displayMask&(1<<i))==0)continue;float w=logicalWidth/(float)count;int slot=col++;
 if(i==DropMetric){
  DrawDropMetric(g,slot*w,w);
  continue;
 }
 using(var fmt=new StringFormat()){
  fmt.Alignment=StringAlignment.Center;
  using(var f=FitLabel(g,labels[i],w-6,16))using(var b=new SolidBrush(Color.White))
   g.DrawString(labels[i],f,b,new RectangleF(slot*w,16,w,23),fmt);
  using(var f=FitFont(g,vals[i],w-8,25))using(var b=new SolidBrush(i==0?tone:i==6&&innText!="완료"?Color.FromArgb(133,223,155):(i>=4||(i==1&&ShowPausedTime()))?Gold():Color.White))
   g.DrawString(vals[i],f,b,new RectangleF(slot*w,39,w,35),fmt);
 }
 }
 if((displayMask&1)==0)return;
 var rect=new Rectangle(16,82,logicalWidth-32,13);using(var p=Rounded(rect,8))using(var b=new SolidBrush(Color.FromArgb(53,57,66))){g.FillPath(b,p);if(hasValue&&ratio>0){g.SetClip(p);using(var fill=new SolidBrush(tone))using(var fp=Rounded(new Rectangle(16,82,Math.Max(8,(int)((logicalWidth-32)*ratio)),13),8))g.FillPath(fill,fp);g.ResetClip();}}
 }
 protected override void OnFormClosing(FormClosingEventArgs e){if(!quitting && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;ShowInTaskbar=false;return;}base.OnFormClosing(e);}
 protected override void OnFormClosed(FormClosedEventArgs e){if(pauseRegistered)UnregisterHotKey(Handle,902);if(cycleRegistered)UnregisterHotKey(Handle,901);keyTimer.Stop();timer.Stop();FinishHistory();StopDrop();if(opacitySettings!=null)opacitySettings.Close();tray.Visible=false;tray.Dispose();base.OnFormClosed(e);}
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.ExStyle=(cp.ExStyle | 0x00000080 | 0x08000000 | 0x00080000 | 0x00000020) & ~0x00040000; return cp; } }
 protected override void WndProc(ref Message m){
  if(m.Msg==EndSessionMessage&&ShouldClearSession(m.Msg,m.WParam,m.LParam))
   ClearSession(HistoryPath(),UpdateStatePath());
  if(m.Msg==0x0312&&m.WParam.ToInt32()==902){return;}if(m.Msg==0x0312&&m.WParam.ToInt32()==901){if(trackedGame!=IntPtr.Zero&&((m.LParam.ToInt64()>>16)&65535)==(int)(cycleKey&Keys.KeyCode))CycleInput(true);return;}if(m.Msg==0x02E0){Invalidate();return;}if(m.Msg==0x0084){m.Result=new IntPtr(CanMove?1:-1);return;}if(m.Msg==0x0021){m.Result=new IntPtr(3);return;}base.WndProc(ref m);}
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
 [StructLayout(LayoutKind.Sequential)] struct RECT {public int L,T,R,B;}
 [StructLayout(LayoutKind.Sequential)] struct PT {public int X,Y;}
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref PT p);
 [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
 [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
 string lastOverlayPaintState;
 void RefreshOverlay(){if(!Visible)return;string state=String.Join("|",new string[]{hasValue.ToString(),ratio.ToString("R",System.Globalization.CultureInfo.InvariantCulture),HuntText(),AverageText(),battles.ToString(),dropTotal.ToString(),hourly.ToString(),hourlyMinute==0?"0":"1",ShowPausedTime().ToString(),displayMask.ToString(),metricOrder,DropText(showDropKinds),innText,InnBannerVisible().ToString(),Width.ToString(),Height.ToString(),uiScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture)});if(state!=lastOverlayPaintState){lastOverlayPaintState=state;Invalidate();}}
 void Hold(){RefreshOverlay();}
 static bool Green(Color c){return c.G>65 && c.G>c.R*1.20 && c.G>c.B*1.8;}
 static bool Gray(Color c){return c.R>=35 && c.R<=110 && Math.Abs(c.R-c.G)<=15 && Math.Abs(c.G-c.B)<=18;}
 static bool Dark(Color c){return c.R<25&&c.G<25&&c.B<25;}
 string lastStatus=""; void Status(string value){if(value!=lastStatus){lastStatus=value;if(value.StartsWith("Capture error:",StringComparison.Ordinal))Log(value);}}
 long nextSearch=0; Stopwatch uptime=Stopwatch.StartNew();
 IntPtr FindGame(){RefreshClients(false);return MainClientHandle();}
 bool logicalBaseClient=false;
 string gaugeProfile="scaled", gaugeGeometry="", gaugeDiagnostic="", publishedLayout="";
 void GaugeLog(string message){if(gaugeDiagnostic!=message){gaugeDiagnostic=message;Log("Gauge: "+message);}}
 void PublishProfile(string profile){gaugeProfile=profile;try{if(dropFolder!=null){string path=Path.Combine(dropFolder,"layout.txt");string value=gaugeGeometry+" "+profile;if(publishedLayout!=path+value||!File.Exists(path)){string tmp=path+".tmp";File.WriteAllText(tmp,value);if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);publishedLayout=path+value;}}}catch(Exception e){Log("Layout: "+e.Message);}}
 bool TryGauge(IntPtr h,Rectangle a,double sx,double sy,out int bestFill){
 bestFill=0;
 if(Visible&&Bounds.IntersectsWith(a))return false;
 foreach(int x in new int[]{0,a.Width/2,a.Width-1}){PT q=new PT(){X=a.X+x,Y=a.Y+a.Height/2};if(GetAncestor(WindowFromPoint(q),2)!=h)return false;}
 using(Bitmap raw=new Bitmap(a.Width,a.Height))using(Bitmap b=new Bitmap(152,14)){
 using(Graphics g=Graphics.FromImage(raw))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 using(Graphics g=Graphics.FromImage(b)){g.InterpolationMode=(sx>1.05||sy>1.05)?InterpolationMode.Bilinear:InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(raw,new Rectangle(0,0,152,14));}
 // 147 interior pixels; allow small offsets for the client UI.
 int bestScore=-1;
 for(int x=0;x<=4;x++)for(int y=0;y<=4;y++){
 int border=0;for(int i=0;i<147;i++)if(Dark(b.GetPixel(x+i,y))&&Dark(b.GetPixel(x+i,y+9)))border++;
 if(border<140)continue;
 int[] fills=new int[6];int score=0;bool ok=true;
 for(int j=0;j<6;j++){int green=0,good=0;bool empty=false;for(int i=0;i<147;i++){Color c=b.GetPixel(x+i,y+2+j);if(Green(c)&&!empty){green++;good++;}else if(Gray(c)){empty=true;good++;}else{empty=true;}}if(good<143){ok=false;break;}fills[j]=green;score+=good;}
 if(!ok)continue;Array.Sort(fills);if(fills[5]-fills[0]>3)continue;
 score+=border;if(score>bestScore){bestScore=score;bestFill=fills[3];}}
 // Scaled clients can have an antialiased lower border. Require the outer gray rails,
 // a dark upper separator and six consistent contiguous fill rows instead.
 if(bestScore<0 && (sx>1.05||sy>1.05)){
 for(int x=0;x<=4;x++)for(int y=2;y<=3;y++){
 int upper=0,lower=0,separator=0;
 for(int i=0;i<147;i++){if(Gray(b.GetPixel(x+i,y-1)))upper++;if(Gray(b.GetPixel(x+i,y+10)))lower++;if(Dark(b.GetPixel(x+i,y)))separator++;}
 if(upper<120||lower<120||separator<65)continue;
 int[] fills=new int[6];int score=0;bool ok=true;
 for(int j=0;j<6;j++){int green=0,good=0;bool empty=false;for(int i=0;i<147;i++){Color c=b.GetPixel(x+i,y+1+j);if(Green(c)&&!empty){green++;good++;}else if(Gray(c)){empty=true;good++;}else if(i>2){empty=true;}}if(good<140){ok=false;break;}fills[j]=green;score+=good;}
 if(!ok)continue;Array.Sort(fills);if(fills[5]-fills[0]>4)continue;
 score+=upper+lower+separator;if(score>bestScore){bestScore=score;bestFill=fills[3];}}
 }
 if(bestScore<0&&(sx>1.05||sy>1.05)){
 // The scaled gauge has blended borders. Check a contiguous green prefix,
 // neutral remainder, and stable fill across multiple interior rows.
 for(int x=0;x<=4;x++)for(int y=2;y<=6;y++){
 int[] fills=new int[5];bool ok=true;
 for(int j=0;j<5;j++){int green=0,neutral=0,bad=0;bool tail=false;
 for(int i=0;i<147;i++){Color c=b.GetPixel(x+i,y+j);if(Green(c)&&!tail)green++;else if(Gray(c)||Dark(c)){tail=true;neutral++;}else{bad++;if(i>2)tail=true;}}
 if(green<12||bad>5||green+neutral<142){ok=false;break;}fills[j]=green;}
 if(!ok)continue;Array.Sort(fills);if(fills[4]-fills[0]>4)continue;
 int rails=0;for(int i=0;i<147;i++){Color u=b.GetPixel(x+i,y-2),d=b.GetPixel(x+i,Math.Min(13,y+6));if(!Green(u)&&!Green(d))rails++;}
 if(rails<120)continue;bestFill=fills[2];bestScore=rails;break;}
 }
 if(bestScore<0&&(sx>1.05||sy>1.05)){
 // Scaled screenshots show a green interior with blended end pixels.
 // Validate neutral rails and a stable contiguous fill on five rows.
 for(int x=0;x<=4;x++)for(int y=3;y<=5;y++){
 int rails=0;
 for(int i=0;i<147;i++){
 Color u=b.GetPixel(x+i,1),d=b.GetPixel(x+i,12);
 if(NeutralGauge(u)&&NeutralGauge(d))rails++;
 }
 if(rails<130)continue;
 int[] fills=new int[5];bool ok=true;
 for(int j=0;j<5;j++){
 int green=0,bad=0;bool tail=false;
 for(int i=0;i<147;i++){
 Color c=b.GetPixel(x+i,y+j);
 if(Green(c)){if(tail)bad++;else green++;}
 else if(NeutralGauge(c)){if(i>1)tail=true;}
 else{bad++;if(i>1)tail=true;}
 }
 if(green<3||bad>6){ok=false;break;}fills[j]=green;
 }
 if(!ok)continue;Array.Sort(fills);if(fills[4]-fills[0]>3)continue;
 int score=rails+fills[2];
 if(score>bestScore){bestScore=score;bestFill=fills[2];}
 }
 }
 return bestScore>=0;}}
 static bool NeutralGauge(Color c){
 int hi=Math.Max(c.R,Math.Max(c.G,c.B)),lo=Math.Min(c.R,Math.Min(c.G,c.B));
 return hi-lo<=26&&hi<=155;
 }
 string lastGaugeDebug="";
 bool TryProfileGauge(IntPtr h,PT pt,int width,int height,out int fill){
 fill=0;int x,y,w;
 if(width==1280&&height==960){x=110;y=840;w=183;}
 else if(width==1440&&height==1080){x=123;y=946;w=206;}
 else return false;
 Rectangle a=new Rectangle(pt.X+x-4,pt.Y+y-10,w+8,21);
 if(Visible&&Bounds.IntersectsWith(a))return false;
 foreach(int qx in new[]{0,a.Width/2,a.Width-1}){PT q=new PT(){X=a.X+qx,Y=a.Y+a.Height/2};if(GetAncestor(WindowFromPoint(q),2)!=h)return false;}
 using(var b=new Bitmap(a.Width,a.Height)){
 using(var g=Graphics.FromImage(b))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 int best=-1;
 for(int dx=-3;dx<=3;dx++)for(int dy=-3;dy<=3;dy++){
 int left=4+dx,mid=10+dy;int[] counts=new int[3];int score=0;bool ok=true;
 for(int j=0;j<3;j++){
 int n=0,bad=0;bool tail=false;
 for(int i=0;i<w;i++){Color c=b.GetPixel(left+i,mid+j-1);if(Green(c)&&!tail)n++;else if(Gray(c)){tail=true;}else{bad++;if(i>2)tail=true;}}
 if(bad>Math.Max(4,w/25)){ok=false;break;}counts[j]=n;score+=w-bad;
 }
 if(!ok)continue;Array.Sort(counts);if(counts[2]-counts[0]>4)continue;
 int rails=0;for(int i=5;i<w-5;i++){Color u=b.GetPixel(left+i,mid-6),d=b.GetPixel(left+i,mid+7);if(!Green(u)&&!Green(d)&& (Gray(u)||Dark(u))&&(Gray(d)||Dark(d)))rails++;}
 if(rails<(w-10)*0.75)continue;
 if(counts[1]<3)continue; // Do not mistake a gray panel for an empty gauge.
 score+=rails;if(score>best){best=score;fill=(int)Math.Round(147.0*counts[1]/w);}
 }
 string key=width+"x"+height+":"+(best>=0);
 if(lastGaugeDebug!=key){lastGaugeDebug=key;try{if(dropFolder!=null&&Environment.GetEnvironmentVariable("CEX_DIAGNOSTICS")=="1")b.Save(Path.Combine(dropFolder,"gauge-"+width+"x"+height+(best>=0?"-ok":"-fail")+".png"),System.Drawing.Imaging.ImageFormat.Png);}catch(Exception e){Log("Gauge debug: "+e.Message);}}
 return best>=0;
 }}
 static bool NeedsClockInset(int clientTop,int outerTop,int areaTop,int overlayHeight){
  return Math.Max(areaTop,outerTop-overlayHeight)+overlayHeight>clientTop;
 }
 void Tick(){try{
 PollBaekchil();PollInn();
 IntPtr h=FindGame();
 if(h!=trackedGame){
  pauseWaitForEnd=false;innReader.Reset();InterruptCount();trackedGame=h;PublishTarget(h);hasValue=false;ratio=0;
 }
 bool present=h!=IntPtr.Zero,minimized=present&&IsIconic(h);
 if(!present&&huntTime.IsRunning)InterruptCount();
 SetActivity(present,minimized);
 long now=uptime.ElapsedMilliseconds;
 ServiceWorker(present,now);ScheduleCleanup(now);
 PollUpdate();if(quitting||IsDisposed)return;
 if(!present){if(Visible)Hide();return;}
 long minute=(long)(HuntElapsed.TotalSeconds/30);if(huntTime.IsRunning&&!paused&&minute>hourlyMinute){hourlyMinute=minute;hourly=(long)(dropTotal*3600.0/HuntElapsed.TotalSeconds);}
 UpdateHunt();
 if(!overlayEnabled)Hide();
 RECT r; PT pt=new PT();
 if(minimized||!IsWindowVisible(h)||!GetClientRect(h,out r)||!ClientToScreen(h,ref pt)||r.R<=0||r.B<=0){
  Status("Game unavailable or minimized");Hide();CaptureUnavailable();Hold();return;
 }
 ScanInn(h,pt,r);
 Status("Client size: "+r.R+"x"+r.B);
 RECT outer; if(!GetWindowRect(h,out outer)){Hide();CaptureUnavailable();return;}
 var screen=Screen.FromHandle(h);var work=screen.WorkingArea;var display=screen.Bounds;
 bool full=pt.X<=display.Left+2&&pt.Y<=display.Top+2&&pt.X+r.R>=display.Right-2&&pt.Y+r.B>=display.Bottom-2;
 var area=full?display:work;
 float dpi=GetScale(h);
 int outerWidth=Math.Min(area.Width,Math.Max(400,r.R));
 int outerHeight=OverlayHeight(Math.Min(dpi,outerWidth/650f));
 // At the top of the desktop, clamping an external overlay can cover the clock.
 bool inside=full||(positionMode!=2&&NeedsClockInset(pt.Y,outer.T,area.Top,outerHeight));
 int inset=inside?(int)Math.Ceiling(180*r.R/1024.0):0;
 int newWidth=Math.Min(area.Width,Math.Max(400,r.R-2*inset));
 ResizeOverlay(newWidth,Math.Min(dpi,newWidth/650f));
 Point target=new Point(Math.Max(area.Left,Math.Min(pt.X+(r.R-Width)/2,area.Right-Width)),inside?Math.Max(area.Top,pt.Y):Math.Max(area.Top,outer.T-Height));
 if(positionMode==2){if(!freeSaved){freePosition=target;freeSaved=true;}target=freePosition;}
 if(!moving&&Location!=target)Location=target;
 if(hideInactive&&GetForegroundWindow()!=h)Hide();
 if(overlayEnabled&&(!hideInactive||GetForegroundWindow()==h)){bool wasHidden=!Visible;if(wasHidden)Show();if(Visible&&(wasHidden||GetForegroundWindow()==h))SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0013);}

 double sx=r.R/1024.0,sy=r.B/768.0;
 logicalBaseClient=(r.R==1024&&r.B==768)||(dpi>1.01&&Math.Abs(r.R-1024*dpi)<=3&&Math.Abs(r.B-768*dpi)<=3);
 string geometry=r.R+"x"+r.B;if(geometry!=gaugeGeometry){gaugeGeometry=geometry;PublishProfile("scaled");Log("Capture geometry: "+geometry+" DPI="+dpi+" logicalBase="+logicalBaseClient);}
 Rectangle scaled=new Rectangle(pt.X+(int)Math.Round(86*sx),pt.Y+(int)Math.Round(666*sy),Math.Max(1,(int)Math.Round(152*sx)),Math.Max(1,(int)Math.Round(14*sy)));
 Rectangle native=new Rectangle(pt.X+86,pt.Y+r.B-102,152,14);
 bool canNative=!logicalBaseClient&&r.R>=238&&r.B>=102;
 int bestFill=0;bool found=false;string profile=gaugeProfile;
 if(TryProfileGauge(h,pt,r.R,r.B,out bestFill)){found=true;profile="scaled";}
 if(!found&&canNative&&profile=="native")found=TryGauge(h,native,1,1,out bestFill);
 if(!found){profile="scaled";found=TryGauge(h,scaled,sx,sy,out bestFill);}
 if(!found&&canNative){for(int dy=-4;dy<=4&&!found;dy+=2){for(int dx=-2;dx<=2&&!found;dx+=2){if(dx==0&&dy==0)continue;Rectangle shifted=scaled;shifted.Offset(dx,dy);found=TryGauge(h,shifted,sx,sy,out bestFill);}}}
 if(!found&&canNative&&gaugeProfile!="native"){profile="native";found=TryGauge(h,native,1,1,out bestFill);}
 if(!found){GaugeLog(geometry+" not found; scaled="+scaled+" native="+native);bool clock,result;ReadBattleHud(h,pt,sx,sy,out clock,out result);ObserveCombatFrame(clock,result);Hold();return;}
 PublishProfile(profile);GaugeLog(geometry+" found "+profile);ObserveBattleClock(false,true,false);ObserveGauge(true);ratio=bestFill/147.0;hasValue=true;

 RefreshOverlay();
 }catch(Exception ex){Status("Capture error: "+ex.Message);if(trackedGame==IntPtr.Zero||!IsWindow(trackedGame)){Hide();InterruptCount();}else CaptureUnavailable();Hold();}finally{if(!quitting&&!IsDisposed)Checkpoint();}}
}

internal static class CexUpdate {
 // The release workflow reads the first literal Version constructor.
 internal static readonly Version CurrentVersion = new Version("0.7.15");
 internal static bool ShouldInstall(string value,bool force){
  Version candidate;
  if(String.IsNullOrEmpty(value)||!Valid(value)||!Version.TryParse(value,out candidate))return false;
  int comparison=candidate.CompareTo(CurrentVersion);
  return comparison>0 || (comparison<0 && force && candidate>=new Version("0.6.30"));
 }
 const string Root="https://github.com/psw2972-create/CEX/releases/download/v";
 const string Manifest="https://raw.githubusercontent.com/psw2972-create/CEX/main/update-exe.json";
 static void Log(Exception e){try{string d=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CUCKOO","Logs");Directory.CreateDirectory(d);File.AppendAllText(Path.Combine(d,"update.log"),DateTime.Now+" "+e+Environment.NewLine);}catch{}}
 static string Hash(string p){using(var h=System.Security.Cryptography.SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
 static string Q(string s){return "\""+s+"\"";}
 static bool Valid(string v){return System.Text.RegularExpressions.Regex.IsMatch(v,@"^\d+\.\d+\.\d+$");}
 public class Download{public string path;public string hash;}
 public static Download Fetch(){string tmp=null;try{
 System.Net.ServicePointManager.SecurityProtocol=(System.Net.SecurityProtocolType)3072;
 using(var w=new Client()){string j=w.DownloadString(Manifest);var m=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(j);string v=m["version"],hash=m["sha256"];
 string rollback;bool force=m.TryGetValue("force_rollback",out rollback)&&String.Equals(rollback,"true",StringComparison.OrdinalIgnoreCase);if(!ShouldInstall(v,force))return null;
 if(!System.Text.RegularExpressions.Regex.IsMatch(hash,"^[a-fA-F0-9]{64}$"))throw new IOException("Invalid hash");
 string exe=Application.ExecutablePath;tmp=Path.Combine(Path.GetDirectoryName(exe),"CEX-update-"+Guid.NewGuid().ToString("N")+".exe");w.DownloadFile(Root+v+"/CUCKOO.exe",tmp);
 if(!Hash(tmp).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new IOException("Update hash mismatch");
 return new Download{path=tmp,hash=hash};}
 }catch(Exception e){Log(e);if(tmp!=null)try{File.Delete(tmp);}catch{}return null;}}
 public static void Launch(Download u){if(!Hash(u.path).Equals(u.hash,StringComparison.OrdinalIgnoreCase))throw new IOException("Update hash mismatch");Process.Start(new ProcessStartInfo(u.path,"--apply "+Q(Application.ExecutablePath)+" "+Process.GetCurrentProcess().Id+" "+u.hash){UseShellExecute=true,Verb="runas"});}
 static string BackupPath(string target){using(var sha=System.Security.Cryptography.SHA256.Create()){string key=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(target).ToUpperInvariant()))).Replace("-","");return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CUCKOO","Backup",key+".bak");}}
 public static void CleanupBackup(){try{File.Delete(BackupPath(Application.ExecutablePath));File.Delete(Application.ExecutablePath+".bak");}catch(Exception e){Log(e);}}
 public static void Cleanup(string[] a){if(a.Length!=2||a[0]!="--updated")return;try{string p=a[1];if(Path.GetDirectoryName(p)!=Path.GetDirectoryName(Application.ExecutablePath)||!Path.GetFileName(p).StartsWith("CEX-update-",StringComparison.Ordinal))return;for(int i=0;i<20;i++){try{File.Delete(p);break;}catch(IOException){System.Threading.Thread.Sleep(100);}}}catch(Exception e){Log(e);}}
 public static bool Apply(string[] a){if(a.Length!=4||a[0]!="--apply")return false;string target=a[1],self=Application.ExecutablePath,backup=BackupPath(target);bool replaced=false;try{
 if(!Hash(self).Equals(a[3],StringComparison.OrdinalIgnoreCase))throw new IOException("Hash mismatch");
 if(!String.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(self),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(self).StartsWith("CEX-update-",StringComparison.Ordinal))throw new IOException("Invalid update path");
 try{using(var p=Process.GetProcessById(int.Parse(a[2])))if(!p.WaitForExit(15000))throw new IOException("Previous process still running");}catch(ArgumentException){}
 string staged=self+".stage";File.Copy(self,staged,true);Directory.CreateDirectory(Path.GetDirectoryName(backup));File.Copy(target,backup,true);File.Replace(staged,target,null);replaced=true;
 Process.Start(new ProcessStartInfo(target,"--updated "+Q(self)){UseShellExecute=false});
 }catch(Exception e){Log(e);try{if(replaced){string rollback=self+".rollback";File.Copy(backup,rollback,true);File.Replace(rollback,target,null);}Process.Start(new ProcessStartInfo(target,"--skip-update"){UseShellExecute=false});}catch(Exception x){Log(x);}}return true;}
 class Client:System.Net.WebClient{protected override System.Net.WebRequest GetWebRequest(Uri u){var r=base.GetWebRequest(u);r.Timeout=8000;var h=r as System.Net.HttpWebRequest;if(h!=null)h.ReadWriteTimeout=8000;return r;}}
}


// Startup only. The app mutex serializes launches; the date survives updates and hunt resets.
internal sealed class BaekchilReminder {
 readonly string folder;
 string DisabledPath { get { return Path.Combine(folder, "baekchil.off"); } }
 public BaekchilReminder(string directory) { folder = directory; }
 public bool Enabled {
  get { return !File.Exists(DisabledPath); }
  set {
   Directory.CreateDirectory(folder);
   if (value) File.Delete(DisabledPath);
   else File.WriteAllText(DisabledPath, "off");
  }
 }

 // Check only the current local day, including the first tick after sleep.
 // Keep file I/O off the normal tick and leave failed dispatches retryable.
 DateTime? checkedDay;
 public bool Poll(DateTime localTime, Action<string> notify) {
  DateTime day = localTime.Date;
  if (checkedDay == day) return false;
  NotifyIfDue(day, notify);
  checkedDay = day;
  return true;
 }
 void NotifyIfDue(DateTime localTime, Action<string> notify) {
  if (localTime.DayOfWeek != DayOfWeek.Friday && localTime.DayOfWeek != DayOfWeek.Sunday) return;
  if (!Enabled) return;
  string day = localTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
  Directory.CreateDirectory(folder);
  string path = Path.Combine(folder, "baekchil-last.txt");
  if (File.Exists(path) && File.ReadAllText(path).Trim() == day) return;

  // Persist before dispatch so a quick exit cannot produce a second notification.
  File.WriteAllText(path, day);
  try { notify("백칠퀘"); }
  catch { File.Delete(path); throw; }
 }
}

internal sealed class InnTimer {
 readonly string path;
 long due;
 bool notified;
 long bannerUntil;
 public void StartBanner(long nowMs){bannerUntil=nowMs+8000;}
 public bool ShowBanner(long nowMs){return nowMs<bannerUntil;}
 public static bool IsUpdateRestart(string[] args){
  return args.Length>1 && (args[1]=="--updated" || args[1]=="--skip-update");
 }
 public InnTimer(string path,bool updateRestart=false){
  this.path=path;
  if(!File.Exists(path))return;
  var parts=File.ReadAllText(path).Split(',');
  long ticks;
  if(parts.Length==2 && long.TryParse(parts[0],out ticks) && ticks>0 && ticks<=DateTime.MaxValue.Ticks){
   // A user launch reminds once even if the previous session already notified.
   // An updater restart continues that session, including pending completions.
   due=ticks;notified=updateRestart && parts[1]=="1";
  }
 }
 void Save(long next,bool sent){
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  string temp=path+".tmp";
  File.WriteAllText(temp,next+","+(sent?"1":"0"));
  if(File.Exists(path))File.Replace(temp,path,null);
  else File.Move(temp,path);
  due=next;notified=sent;
 }
 public void Observe(int remaining,DateTime utc){
  if(remaining==InnReader.Clear){if(due!=0)Save(0,false);return;}
  if(remaining<0)return;
  if(remaining==0 && due!=0 && due<=utc.Ticks)return;
  long next=utc.AddSeconds(remaining).Ticks;
  if(remaining>0 && due>utc.Ticks && Math.Abs(next-due)<=TimeSpan.TicksPerSecond)return;
  Save(next,false);
 }
 public void Poll(DateTime utc,bool enabled,Action notify){
  if(due==0 || due>utc.Ticks || notified)return;
  if(enabled)notify();
  Save(due,true);
 }
 public string Text(DateTime utc){
  if(due==0)return "--:--:--";
  long seconds=(due-utc.Ticks+TimeSpan.TicksPerSecond-1)/TimeSpan.TicksPerSecond;
  if(seconds<=0)return "완료";
  return String.Format("{0:00}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);
 }
}
// Recognition coordinates use the 1024x768 client. Pixels stay in memory.
internal sealed class InnReader {
 const int X=160,Y=96,W=704;
 byte[] pixels;
 int Offset(int x,int y){return ((y-Y)*W+x-X)*4;}
 int Red(int x,int y){return pixels[Offset(x,y)+2];}
 int Green(int x,int y){return pixels[Offset(x,y)+1];}
 static int Bits(int n){int count=0;while(n!=0){count++;n&=n-1;}return count;}
 // Binary column signatures for the inn title, timer units and two digit sizes.
 static readonly int[] Title = {32,806,1209,1193,1193,1193,1193,1209,806,32,0,0,63,804,1188,1188,1188,1215,1162,1162,831,0,0,0,14,1937,1169,1169,1169,1166,1152,1152,1983,0,0,0,128,159,145,145,145,1937,145,145,159,128,0,0,128,144,144,136,132,1923,132,136,144,144,0,4,52,589,1357,1332,1284,1280,1407,1288,639};
 static readonly int[] Done = {14,977,593,593,590,576,576,991,0,0,0,64,95,81,81,977,81,81,95,64,0,0,38,425,569,553,550,544,512,639,8,0,0,256,281,485,293,293,293,485,290,256};
 static readonly int[] Left = {15,912,656,656,656,656,640,959,4,0,0,32,934,681,681,681,681,681,934,32};
 static readonly int[] Hour = {384,112,15,48,192,256,0,1023,0,0,0,33,417,529,521,518,512,512,639,8};
 static readonly int[] Minute = {32,423,554,554,746,554,554,551,32};
 static readonly int[] Second = {288,292,276,277,461,277,276,292,288};
 static readonly int[] Suffix = {512,384,96,31,96,384,512,0,2047,0,0,0,65,1857,1089,1057,1041,1039,1024,1024,1279,8,8,0,0,2049,1542,504};
 static readonly int[][] Digits = {
  new int[]{252,258,258,258,252,0},
  new int[]{4,4,510,0,0,0},
  new int[]{396,322,290,274,268,0},
  new int[]{132,274,274,274,236,0},
  new int[]{96,88,70,510,64,0},
  new int[]{158,274,274,274,226,0},
  new int[]{252,274,274,274,228,0},
  new int[]{2,2,450,58,6,0},
  new int[]{236,274,274,274,236,0},
  new int[]{156,290,290,290,252,0},
 };
 static readonly int[][] ListDigits = {
  new int[]{510,513,513,513,510,0},
  new int[]{0,2,1023,0,0,0},
  new int[]{902,577,545,529,526,0},
  new int[]{390,513,529,529,494,0},
  new int[]{224,152,134,1023,128,0},
  new int[]{319,529,529,529,481,0},
  new int[]{510,529,529,529,482,0},
  new int[]{7,1,961,49,15,0},
  new int[]{494,529,529,529,494,0},
  new int[]{286,545,545,545,510,0},
 };
 readonly int[] line=new int[864];
 void Scan(int x1,int x2,int y,int height,bool green){
  for(int x=x1;x<x2;x++){
   int mask=0;
   for(int j=0;j<height;j++){
    int k=Offset(x,y+j);
    if(green ? pixels[k+1]>145 && pixels[k+1]-pixels[k+2]>48 :
       pixels[k]>150 && pixels[k+1]>150 && pixels[k+2]>150)mask|=1<<j;
   }
   line[x]=mask;
  }
 }
 bool Match(int x,int[] pattern,int tolerance){
  for(int i=0;i<pattern.Length;i++){
   tolerance-=Bits(line[x+i]^pattern[i]);
   if(tolerance<0)return false;
  }
  return true;
 }
 int Number(int x,int length,int[][] font){
  int n=0;
  for(int k=0;k<length;k++,x+=6){
   int value=-1;
   for(int i=0;i<10;i++)if(font[i]!=null && Match(x,font[i],1)){
    if(value>=0)return -1;
    value=i;
   }
   if(value<0)return -1;
   n=n*10+value;
  }
  return n;
 }
 int SelectedHours(){
  for(int y=164;y<=252;y+=22){
   Scan(552,840,y,12,true);
   if(line[560]==0 && line[561]==0)continue;
   for(int x=590;x<=812;x++){
    if(!Match(x,Suffix,7))continue;
    for(int len=2;len>=1;len--){
     int start=x-6*len;
     if(line[start-3]==0 || line[start-1]!=0)continue;
     int n=Number(start,len,ListDigits);
     if(n>0)return n;
    }
   }
  }
  return 0;
 }
 // Read the displayed remaining time independently of the launch detector.
 // A reduction is already reflected in this value; never subtract the item twice.
 int Remaining(){
  Scan(575,802,422,10,false);
  if(Match(667,Done,12))return 0;
  for(int end=689;end<=744;end++){
   if(!Match(end,Left,5))continue;
   int x=end-6,seconds=0;
   int[][] units={Second,Minute,Hour};
   int[] multiplier={1,60,3600};
   bool any=false;
   for(int k=0;k<3;k++){
    int unit=x-units[k].Length;
    if(!Match(unit,units[k],k==2?5:3))continue;
    int len=2;
    int n=Number(unit-12,len,Digits);
    if(n<0){len=1;n=Number(unit-6,len,Digits);}
    if(n<0 || (k<2 && n>59))return -1;
    seconds+=n*multiplier[k];any=true;
    x=unit-6*len-6;
   }
   if(any && System.Math.Abs((x+6)+(end+20)-1376)<=2)return seconds;
  }
  return -1;
 }
 int RedSlots(){
  int flags=0;
  for(int row=0;row<4;row++)for(int col=0;col<5;col++){
   int n=0;
   for(int y=288+64*row;y<302+64*row;y++)for(int x=180+64*col;x<220+64*col;x++)
    if(Red(x,y)-Green(x,y)>100)n++;
   if(n>85)flags|=1<<(row*5+col);
  }
  return flags;
 }
 bool Occupied(){
  for(int x=542;x<840;x+=85){
   int n=0;
   for(int i=x;i<x+50;i+=2)for(int j=281;j<325;j+=2)if(Green(i,j)>95)n++;
   if(n>25)return true;
  }
  return false;
 }
 int pendingHours,priorFlags,emptyCount,lastTime=-1;
 long pendingAt,observedAt;
 public void Reset(){pendingHours=emptyCount=0;lastTime=-1;}
 public const int Ignore=-1,Clear=-2;
 public int Read(byte[] data,long now){
  pixels=data;
  Scan(660,729,104,11,false);
  if(!Match(660,Title,28)){Reset();return Ignore;}
  int tab=0;
  for(int y=135;y<145;y++)for(int x=0;x<8;x++)tab+=Red(650+x,y)-Red(541+x,y);
  bool occupied=Occupied();
  if(tab>500){
   pendingHours=0;
   if(!occupied){
    lastTime=-1;
    int ink=0;
    for(int y=163;y<177;y++)for(int x=556;x<626;x++)if(Green(x,y)>145)ink++;
    if(ink>12)emptyCount=0;
    else if(++emptyCount==2)return Clear;
    return Ignore;
   }
   emptyCount=0;
   int left=Remaining();
   if(left<0){lastTime=-1;return Ignore;}
   bool stable=lastTime>=0 && now-observedAt<=1000 && lastTime>=left && lastTime-left<=1;
   lastTime=left;observedAt=now;
   return stable?left:Ignore;
  }
  lastTime=-1;emptyCount=0;
  if(tab>=-500){pendingHours=0;return Ignore;}
  if(occupied){
   pendingHours=SelectedHours();pendingAt=now;priorFlags=RedSlots();
  }else if(pendingHours>0 && now-pendingAt<=1200 && (RedSlots()&~priorFlags)!=0){
   int seconds=pendingHours*3600;pendingHours=0;return seconds;
  }
  return Ignore;
 }
}
