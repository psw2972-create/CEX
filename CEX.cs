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
 Keys resetKey=Keys.F6,registeredResetKey;
 bool resetDown=true,resetRegistered,askingReset;
 const int ResetKeyId=903;
 class ClientSlot {public IntPtr h;public int pid;public int slot;public long restoreUntil;public SavedRect restoreTarget;public bool restoreFailed,restoreLogged;}
 public class SavedRect {public int X{get;set;} public int Y{get;set;} public int W{get;set;} public int H{get;set;}}
 System.Collections.Generic.List<ClientSlot> clients=new System.Collections.Generic.List<ClientSlot>();
 System.Collections.Generic.Dictionary<string,SavedRect> positions=new System.Collections.Generic.Dictionary<string,SavedRect>();
 public class MultiPrefs {public bool Cycle{get;set;} public bool Restore{get;set;} public int Key{get;set;} public int? Pause{get;set;} public int? Reset{get;set;}}
 void LoadMulti(){int? savedReset=null;try{var v=Json().Deserialize<MultiPrefs>(File.ReadAllText(DataFile("multi.json")));cycleEnabled=v.Cycle;restoreEnabled=v.Restore;cycleKey=(Keys)v.Key;if(v.Pause.HasValue)hotkey=(Keys)v.Pause.Value;savedReset=v.Reset;}catch{}try{positions=Json().Deserialize<System.Collections.Generic.Dictionary<string,SavedRect>>(File.ReadAllText(DataFile("client_positions.json")));}catch(Exception e){Log("Position load: "+e.Message);}if(positions==null)positions=new System.Collections.Generic.Dictionary<string,SavedRect>();if(cycleKey==hotkey)cycleEnabled=false;resetKey=ResolveReset(savedReset,hotkey,cycleKey);}
 void WriteMulti(Keys pause,Keys main,Keys reset){
  WriteAtomic(DataFile("multi.json"),Json().Serialize(new MultiPrefs{Cycle=cycleEnabled,Restore=restoreEnabled,Key=(int)main,Pause=(int)pause,Reset=(int)reset}),null);
 }
 void SaveMulti(){try{WriteMulti(hotkey,cycleKey,resetKey);}catch(Exception e){Log(e.Message);}}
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
 static Keys ResolveReset(int? saved,Keys pause,Keys main){
  Keys key=saved.HasValue?(Keys)saved.Value:Keys.F6;
  Keys code=key&Keys.KeyCode;
  if(code==Keys.None||code==Keys.Escape||(int)code>254||key==pause||key==main)return Keys.None;
  return key;
 }
 static uint ResetModifiers(Keys key){
  return (uint)(((key&Keys.Alt)!=0?1:0)|((key&Keys.Control)!=0?2:0)|((key&Keys.Shift)!=0?4:0));
 }
 void ReleaseResetKey(){
  if(resetRegistered)UnregisterHotKey(Handle,ResetKeyId);
  registeredResetKey=Keys.None;resetRegistered=false;resetDown=true;
 }
 void SyncResetKey(){
  if(assigning||registeredResetKey==resetKey)return;
  ReleaseResetKey();
  if(resetKey==Keys.None)return;
  registeredResetKey=resetKey;
  resetRegistered=RegisterHotKey(Handle,ResetKeyId,0x4000u|ResetModifiers(resetKey),(uint)(resetKey&Keys.KeyCode));
  if(!resetRegistered)Log("Reset shortcut polling: "+Marshal.GetLastWin32Error());
 }
 bool ResetEdge(bool down,bool match){
  bool fire=down&&match&&!resetDown&&!askingReset&&!assigning&&!quitting&&resetKey!=Keys.None;
  resetDown=down;
  return fire;
 }
 void RequestReset(){
  if(!keyTimer.Enabled||sessionCleared||trackedGame==IntPtr.Zero||!Enabled)return;
  foreach(Form f in Application.OpenForms)if(f!=this&&f!=alertWindow&&f!=opacitySettings)return;
  ResetRecords();
 }
 void ResetMessage(IntPtr param){
  long value=param.ToInt64();
  if(!resetRegistered||registeredResetKey!=resetKey||((value>>16)&65535)!=(int)(resetKey&Keys.KeyCode)||
     (value&15)!=ResetModifiers(resetKey))return;
  if(ResetEdge(true,true))RequestReset();
 }
 void PollKeys(){
  SyncPauseKey();SyncCycleKey();SyncResetKey();
  bool p=ShortcutPressed(hotkey),c=ShortcutPressed(cycleKey);
  if(!assigning && p&&!pauseDown)TogglePause();
  pauseDown=p;PollCycle(c);
  if(!assigning&&resetKey!=Keys.None){
   bool held=Down((int)(resetKey&Keys.KeyCode));
   if(ResetEdge(held,held&&ShortcutPressed(resetKey)&&!Down(91)&&!Down(92)))RequestReset();
  }
 }
 static bool DistinctKeys(Keys pause,Keys main){return pause!=main&&pause!=Keys.None&&main!=Keys.None;}
 static bool DistinctKeys(Keys pause,Keys main,Keys reset){
  return DistinctKeys(pause,main)&&(reset==Keys.None||(reset!=pause&&reset!=main));
 }
 void AssignKey(){
  if(assigning)return;
  assigning=true;ResetCycle();ReleaseResetKey();
  if(pauseRegistered){UnregisterHotKey(Handle,902);pauseRegistered=false;}
  if(cycleRegistered){UnregisterHotKey(Handle,901);cycleRegistered=false;}
  try{
   using(var d=new KeyDialog(this)){
    if(d.ShowDialog(opacitySettings)!=DialogResult.OK)return;
    // Save all three shortcuts atomically before changing active bindings.
    WriteMulti(d.PauseKey,d.MainKey,d.ResetKey);
    hotkey=d.PauseKey;cycleKey=d.MainKey;resetKey=d.ResetKey;
    try{WriteAtomic(DataFile("hotkey.txt"),((int)hotkey).ToString(),null);}catch(Exception ex){Log(ex.Message);}
   }
  }catch(Exception e){Log(e.Message);MessageBox.Show("단축키를 저장하지 못했습니다.","CUCKOO");}
  finally{
   resetDown=pauseDown=cycleDown=true;assigning=false;registeredKey=registeredPauseKey=Keys.None;
   if(opacitySettings!=null)opacitySettings.Invalidate();
  }
 }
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
 class KeyDialog:Painted{
  public Keys PauseKey,MainKey,ResetKey;
  int waiting=-1;
  string hint="";
  static readonly Rectangle ResetBox=new Rectangle(22,278,132,38),DoneBox=new Rectangle(358,278,120,38),CloseBox=new Rectangle(444,8,42,40);
  public KeyDialog(CEX o):base(o,500,336){PauseKey=o.hotkey;MainKey=o.cycleKey;ResetKey=o.resetKey;Text="단축키 설정";}
  static string KeyName(Keys k){
   if(k==Keys.None)return "미지정";
   return ((k&Keys.Control)!=0?"Ctrl+":"")+((k&Keys.Alt)!=0?"Alt+":"")+((k&Keys.Shift)!=0?"Shift+":"")+
    ((k&Keys.KeyCode)==Keys.Oemtilde?"`":(k&Keys.KeyCode).ToString());
  }
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;Setup(g);Txt(g,Text,20,Ink,22,16,true);Center(g,"×",CloseBox,Muted,24);
   Fill(g,new Rectangle(22,61,456,177),PanelColor);
   for(int i=0;i<3;i++){
    int y=74+i*58;
    Txt(g,i==0?"사냥 일시정지 / 재개":i==1?"본클라 활성화":"측정 초기화",16,Ink,36,y+5,true);
    var box=new Rectangle(204,y,173,33);
    Fill(g,box,waiting==i?Selected:Color.FromArgb(25,27,31));
    string value=waiting==i?"키 입력 대기":KeyName(i==0?PauseKey:i==1?MainKey:ResetKey);
    using(var font=FitFont(g,value,165,16))
    using(var brush=new SolidBrush(waiting==i?Accent:Ink))
    using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
     g.DrawString(value,font,brush,box,fmt);
    var change=new Rectangle(387,y,78,33);
    Fill(g,change,Selected);Center(g,waiting==i?"취소":"변경",change,Accent);
   }
   Center(g,hint.Length>0?hint:waiting>=0?"사용할 키를 누르세요. Esc로 취소합니다.":ResetKey==Keys.None?"측정 초기화 키를 지정해 주세요.":"측정 초기화는 확인 후 실행됩니다.",new Rectangle(15,240,470,32),hint.Length>0?Color.Salmon:Muted,14);
   Fill(g,ResetBox,PanelColor);Center(g,"기본값 복원",ResetBox,Ink);
   Fill(g,DoneBox,Accent);Center(g,"완료",DoneBox,Color.FromArgb(18,40,26));
  }
  protected override void OnMouseUp(MouseEventArgs e){
   if(e.Button!=MouseButtons.Left)return;
   Point p=Logical(e.Location);hint="";
   if(CloseBox.Contains(p)){DialogResult=DialogResult.Cancel;return;}
   for(int i=0;i<3;i++)if(new Rectangle(204,74+i*58,261,33).Contains(p))waiting=waiting==i?-1:i;
   if(ResetBox.Contains(p)){PauseKey=Keys.F4;MainKey=Keys.Oemtilde;ResetKey=Keys.F6;waiting=-1;}
   if(DoneBox.Contains(p)){
    if(waiting>=0)hint="키 입력을 완료하거나 취소해 주세요.";
    else if(!DistinctKeys(PauseKey,MainKey,ResetKey))hint="각 기능에는 서로 다른 키를 지정해 주세요.";
    else DialogResult=DialogResult.OK;
   }
   Invalidate();
  }
  protected override bool ProcessCmdKey(ref Message m,Keys key){
   if(key==Keys.Escape){
    if(waiting<0)DialogResult=DialogResult.Cancel;
    else{waiting=-1;hint="";Invalidate();}return true;
   }
   if(waiting<0)return base.ProcessCmdKey(ref m,key);
   Keys code=key&Keys.KeyCode;
   if(code==Keys.ShiftKey||code==Keys.ControlKey||code==Keys.Menu||code==Keys.LWin||code==Keys.RWin||code==Keys.None)return true;
   if((waiting!=0&&key==PauseKey)||(waiting!=1&&key==MainKey)||(waiting!=2&&key==ResetKey))hint="다른 기능에 이미 지정한 단축키입니다.";
   else{if(waiting==0)PauseKey=key;else if(waiting==1)MainKey=key;else ResetKey=key;waiting=-1;hint="";}
   Invalidate();return true;
  }
 }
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
   savedHistory=v;savedRaw=rawDrop;retrySave=0;historyError=false;saveWarning=false;return true;
  }catch(Exception e){
   retrySave=uptime.ElapsedMilliseconds+5000;
   if(!historyError){
    historyError=true;Log("Hunt history save: "+e.Message);
    saveWarning=true;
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
   RestoreUpdateNotice(updated);
   RecoverHistory(HistoryPath(),UpdateStatePath(),updated||(a.Length>1&&a[1]=="--skip-update"));

  }catch(Exception e){Log(e.ToString());}
 }
 bool ClearHistory(string path,string transfer){
  try{
   foreach(string file in new[]{transfer+".tmp",transfer,path+".tmp",path+".bak",path,path+".clear"})File.Delete(file);
   pendingClearTransfer=null;
   savedHistory=null;savedRaw=null;retrySave=0;historyError=false;saveWarning=false;return true;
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
 bool HasOpenDialog(){
  foreach(Form f in Application.OpenForms)if(f!=this&&f!=alertWindow)return true;
  return false;
 }
 void PollUpdate(){if(sessionCleared||pendingClearTransfer!=null)return;if(uptime.ElapsedMilliseconds>=nextUpdateCheck)StartUpdateCheck();var u=pendingUpdate;if(u==null)return;if(workerStopping||finalFolder!=null||(trackedGame==IntPtr.Zero&&dropWorker!=null)||assigning||HasOpenDialog()||(alertClock.Busy&&Visible)||huntTime.IsRunning||pendingBattle||battleStart>=0||(!fieldSeen&&trackedGame!=IntPtr.Zero))return;try{if(dropFolder!=null&&!ReadSnapshot(dropFolder))return;WriteAtomic(UpdateStatePath(),Json().Serialize(CaptureHistory()),null);CexUpdate.Launch(u);pendingUpdate=null;quitting=true;Close();}catch(Exception e){Log(e.ToString());pendingUpdate=null;try{File.Delete(UpdateStatePath());File.Delete(u.path);}catch{}}}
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
   resetDown=pauseDown=true;ResetCycle();keyTimer.Start();
  }else if(!present && keyTimer.Enabled){
   keyTimer.Stop();ResetCycle();ReleaseResetKey();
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
   if(baekchil.Poll(DateTime.Now, text => BeginBanner(AlertKind.Weekly,"오늘은 백칠퀘 하는 날!")))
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
 ReadLogin(Array.IndexOf(Environment.GetCommandLineArgs(),LoginArgument)<0);LoadExtra();baekchilEnabled=baekchil.Enabled;StartDrop();RestoreUpdate();keyTimer.Interval=25;keyTimer.Tick+=(s,e)=>{try{PollKeys();}catch(Exception ex){Log(ex.Message);}};timer.Interval=100;timer.Tick+=(s,e)=>Tick();timer.Start();Shown+=(s,e)=>{Tick();var a=Environment.GetCommandLineArgs();if(a.Length>1&&a[1]=="--updated")CexUpdate.CleanupBackup();CexUpdate.ScheduleReplacementCleanup();StartUpdateCheck();};}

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
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);resetDown=true;resetRegistered=false;registeredResetKey=Keys.None;registeredKey=registeredPauseKey=Keys.None;cycleRegistered=pauseRegistered=false;EnsureClickThrough();}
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
 enum AlertKind { Update,Weekly,Complete,Advance,SaveError }
 sealed class BannerClock {
  public AlertKind Kind;
  public int Duration,Left;
  public int Seconds {get{return (Left+999)/1000;}}
  long last;
  public bool Busy {get{return Left>0;}}
  public void Start(AlertKind kind,long now){
   Kind=kind;Left=Duration=kind==AlertKind.Update?5000:10000;last=now;
  }
  public void Step(long now,bool visible){
   if(!visible){last=-1;return;}
   if(last>=0&&now>=last&&now-last<=2000)Left=Math.Max(0,Left-(int)(now-last));
   last=now;
  }
 }
 readonly BannerClock alertClock=new BannerClock();
 AlertWindow alertWindow;
 bool advanceEnabled,muteAlerts,updatePending,saveWarning;
 int advanceHours=1;
 long alertRetry;
 string UpdateNoticePath(){return DataFile("update-notice.txt");}
 void RestoreUpdateNotice(bool updated){
  updatePending=updated;
  try{
   string path=UpdateNoticePath(),version=CexUpdate.CurrentVersion.ToString();
   if(updated)WriteAtomic(path,version,null);
   else updatePending=File.Exists(path)&&File.ReadAllText(path).Trim()==version;
  }catch(Exception e){Log("Update banner: "+e.Message);}
 }
 static Rectangle AlertBounds(Rectangle overlay,Rectangle work){
  int width=Math.Min(work.Width,Math.Max(300,(int)Math.Round(overlay.Width*.454)));
  // The reference banner is 1260 by 144. Keep that aspect across client widths.
  int height=Math.Max(34,(int)Math.Round(width*144.0/1260));
  int x=Math.Max(work.Left,Math.Min(work.Right-width,overlay.Left+(overlay.Width-width)/2));
  int gap=Math.Max(5,height/6),y=overlay.Bottom+gap;
  if(y+height>work.Bottom)y=overlay.Top-gap-height;
  return new Rectangle(x,Math.Max(work.Top,y),width,height);
 }
 sealed class AlertWindow:Form {
  public string Caption;
  public float Progress;
  public AlertKind Kind;
  public AlertWindow(){
   FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
   AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
   DoubleBuffered=true;Opacity=1.0;
  }
  protected override void OnHandleCreated(EventArgs e){
   base.OnHandleCreated(e);
   // The click-through layered window needs explicit alpha even at full opacity.
   SetLayeredWindowAttributes(Handle,0,255,2);
  }
  protected override bool ShowWithoutActivation{get{return true;}}
  protected override CreateParams CreateParams{get{
   var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80|0x80000|0x20;return cp;
  }}
  protected override void WndProc(ref Message m){
   if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}
   if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
   base.WndProc(ref m);
  }
  public void Place(Rectangle r){
   if(Bounds==r)return;
   Bounds=r;
   using(var shape=Rounded(ClientRectangle,Math.Max(8,Height/3)))Region=new Region(shape);
  }
  public int Seconds;
  static Color Mix(Color a,Color b,int percent){
   return Color.FromArgb(a.R+(b.R-a.R)*percent/100,a.G+(b.G-a.G)*percent/100,a.B+(b.B-a.B)*percent/100);
  }
  void PaintSymbol(Graphics g,Color accent){
   using(var pen=new Pen(accent,2.6f)){
    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
    if(Kind==AlertKind.Update){
     g.DrawLine(pen,16,3,16,21);
     g.DrawLines(pen,new[]{new Point(9,14),new Point(16,21),new Point(23,14)});
     g.DrawLines(pen,new[]{new Point(4,21),new Point(4,28),new Point(28,28),new Point(28,21)});
    }else if(Kind==AlertKind.Weekly){
     using(var frame=Rounded(new Rectangle(3,6,26,23),5))g.DrawPath(pen,frame);
     g.DrawLine(pen,4,12,28,12);g.DrawLine(pen,9,3,9,8);g.DrawLine(pen,23,3,23,8);
     using(var fill=new SolidBrush(accent))
      g.FillPolygon(fill,new[]{new Point(16,14),new Point(18,18),new Point(23,19),new Point(19,22),new Point(20,26),new Point(16,24),new Point(12,26),new Point(13,22),new Point(9,19),new Point(14,18)});
    }else{
     g.DrawEllipse(pen,3,3,26,26);
     if(Kind==AlertKind.Complete)
      g.DrawLines(pen,new[]{new Point(9,16),new Point(14,21),new Point(23,11)});
     else if(Kind==AlertKind.Advance)
      g.DrawLines(pen,new[]{new Point(16,8),new Point(16,16),new Point(22,19)});
     else{g.DrawLine(pen,16,9,16,17);g.DrawLine(pen,16,22,16,23);}
    }
   }
  }
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
   g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
   Color accent=Kind==AlertKind.Update?Color.FromArgb(125,205,255):
    Kind==AlertKind.Weekly?Color.FromArgb(255,209,105):
    Kind==AlertKind.SaveError?Color.FromArgb(255,146,133):Color.FromArgb(145,240,188);
   int w=ClientSize.Width,h=ClientSize.Height,pad=h/4,tile=(int)(h*.70f);
   int left=pad+tile+h/5,right=w-pad,barH=Math.Max(2,(int)Math.Round(h*.067));
   // Keep the accent gradient opaque over bright game scenes.
   Color top=Mix(Color.FromArgb(29,38,49),accent,9);
   using(var panel=new LinearGradientBrush(ClientRectangle,top,Color.FromArgb(10,14,21),LinearGradientMode.Vertical))
    g.FillRectangle(panel,ClientRectangle);
   using(var rim=Rounded(new Rectangle(1,1,w-2,h-2),h/3))
   using(var pen=new Pen(Color.FromArgb(58,Color.White),1.2f))g.DrawPath(pen,rim);
   using(var chip=Rounded(new Rectangle(pad,(h-tile)/2,tile,tile),tile/2))
   using(var tint=new SolidBrush(Color.FromArgb(28,accent)))g.FillPath(tint,chip);
   var state=g.Save();
   float icon=tile*.72f;
   g.TranslateTransform(pad+(tile-icon)/2,(h-icon)/2);g.ScaleTransform(icon/32,icon/32);
   PaintSymbol(g,accent);g.Restore(state);
   using(var ink=new SolidBrush(accent)){
    float mid=h*.39f;
    using(var timer=new Font("Malgun Gothic",h*.25f,FontStyle.Bold,GraphicsUnit.Pixel)){
     string label=Seconds+"초";
     SizeF ts=g.MeasureString(label,timer);
     g.DrawString(label,timer,ink,right-ts.Width,mid-ts.Height/2);
     using(var font=FitFont(g,Caption,right-left-ts.Width-h*.15f,h*.37f)){
      SizeF size=g.MeasureString(Caption,font);
      g.DrawString(Caption,font,Brushes.White,left,mid-size.Height/2);
     }
    }
    var track=new Rectangle(left,h-h/6-barH,right-left,barH);
    using(var path=Rounded(track,barH))
    using(var bg=new SolidBrush(Color.FromArgb(53,65,75))){
     g.FillPath(bg,path);
     var clip=g.Save();g.SetClip(path,CombineMode.Intersect);
     using(var shine=new LinearGradientBrush(track,Mix(accent,Color.White,28),accent,LinearGradientMode.Horizontal))
      g.FillRectangle(shine,track.X,track.Y,track.Width*Progress,barH);
     g.Restore(clip);
    }
   }
  }
 }
 const int DefaultVolume=60;
 int alertVolume=DefaultVolume;
 static int VolumeFromX(int x){return Math.Max(0,Math.Min(100,(int)Math.Round((x-60)/4.0)));}
 static byte[] AlertWave(int percent){
  if(percent<=0)return null;
  byte[] bytes=CuckooChime.Wave();
  if(percent==DefaultVolume)return bytes;
  // Embedded chime is stereo signed 16-bit PCM with a 44-byte header.
  percent=Math.Min(100,percent);
  for(int i=44;i+1<bytes.Length;i+=2){
   int value=BitConverter.ToInt16(bytes,i)*percent/DefaultVolume;
   value=Math.Max(short.MinValue,Math.Min(short.MaxValue,value));
   bytes[i]=unchecked((byte)value);bytes[i+1]=unchecked((byte)(value>>8));
  }
  return bytes;
 }
 static void Ring(int percent){
  if(percent<=0)return;
  System.Threading.ThreadPool.QueueUserWorkItem(delegate{
   try{
    using(var stream=new MemoryStream(AlertWave(percent)))
    using(var player=new System.Media.SoundPlayer(stream))player.PlaySync();
   }catch(Exception e){Log("Banner sound: "+e.Message);}
  });
 }
 void PresentBanner(){
  alertWindow.Place(AlertBounds(Bounds,Screen.FromRectangle(Bounds).WorkingArea));
  alertWindow.Seconds=alertClock.Seconds;
  alertWindow.Progress=alertClock.Left/(float)alertClock.Duration;
  if(!alertWindow.Visible)alertWindow.Show(this);
  alertWindow.Invalidate();
 }
 void BeginBanner(AlertKind kind,string caption){
  if(alertWindow==null||alertWindow.IsDisposed)alertWindow=new AlertWindow();
  alertWindow.Kind=kind;alertWindow.Caption=caption;
  alertClock.Start(kind,uptime.ElapsedMilliseconds);
  try{
   PresentBanner();alertWindow.Update();
   if(!alertWindow.Visible)throw new InvalidOperationException("Banner hidden");
  }catch{alertClock.Left=0;throw;}
  Log("Banner shown: "+kind+" durationMs="+alertClock.Duration+" sound="+(!muteAlerts&&alertVolume>0));
  if(!muteAlerts)Ring(alertVolume);
 }
 void ProcessAlerts(bool visible){
  long now=uptime.ElapsedMilliseconds;
  if(now<alertRetry&&visible)return;
  try{
   DateTime utc=DateTime.UtcNow;
   if(alertClock.Busy){
    if((alertClock.Kind==AlertKind.Weekly&&!baekchilEnabled)||
       (alertClock.Kind==AlertKind.Complete&&(!innAlerts||inn==null||!inn.IsComplete(utc)))||
       (alertClock.Kind==AlertKind.Advance&&(!advanceEnabled||inn==null||!inn.InWindow(utc,advanceHours))))
     alertClock.Left=0;
    alertClock.Step(now,visible);
   }
   if(!visible||!alertClock.Busy){
    if(alertWindow!=null&&!alertWindow.IsDisposed&&alertWindow.Visible)alertWindow.Hide();
    if(!visible)return;
   }
   // Only consume an event after the banner can be shown. Remaining events
   // stay in their source state until the preceding banner has expired.
   if(alertClock.Busy){PresentBanner();return;}
   if(updatePending){
    BeginBanner(AlertKind.Update,"자동 업데이트 완료!");updatePending=false;
    File.Delete(UpdateNoticePath());return;
   }
   if(saveWarning){
    BeginBanner(AlertKind.SaveError,"사냥 기록 저장 실패");saveWarning=false;return;
   }
   PollBaekchil();
   if(alertClock.Busy||inn==null)return;
   inn.Poll(utc,innAlerts,delegate{BeginBanner(AlertKind.Complete,"주막 임무 완료!");});
   if(!alertClock.Busy&&advanceEnabled)inn.PollAdvance(utc,advanceHours,
    delegate(string text){BeginBanner(AlertKind.Advance,text);});
  }catch(Exception ex){alertRetry=now+5000;Log("Banner retry: "+ex.Message);}
 }
 void PollInn(){
  long now=uptime.ElapsedMilliseconds;
  if(now<nextInnPoll)return;
  nextInnPoll=now+250;
  try{
   if(inn==null)inn=new InnTimer(DataFile("inn-timer.txt"),InnTimer.IsUpdateRestart(Environment.GetCommandLineArgs()));
   innText=inn.Text(DateTime.UtcNow);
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
  advanceEnabled=p.Length>12&&p[12]=="1";
  if(p.Length<=13||!int.TryParse(p[13],out advanceHours)||advanceHours<1||advanceHours>99)advanceHours=1;
  muteAlerts=p.Length>14&&p[14]=="0";
  if(p.Length<=15||!int.TryParse(p[15],out alertVolume)||alertVolume<0||alertVolume>100)alertVolume=DefaultVolume;
 }
 string FormatPrefs(){
  return "0,"+positionMode+","+freeSaved+","+freePosition.X+","+freePosition.Y+","+(hideInactive?"1":"0")+","+displayMask+","+metricOrder+","+(innAlerts?"1":"0")+","+(showDropKinds?"1":"0")+
   (advanceEnabled||advanceHours>1||muteAlerts||alertVolume!=DefaultVolume?
    (battleOnly?",1":",0")+(deleteOnExit?",1":",0")+(advanceEnabled?",1":",0")+","+advanceHours+(muteAlerts?",0":",1")+(alertVolume==DefaultVolume?"":","+alertVolume):
    (deleteOnExit?(battleOnly?",1,1":",0,1"):(battleOnly?",1":"")));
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
 void ResetRecords(){
  if(askingReset||assigning||quitting||sessionCleared)return;
  askingReset=true;
  try{if(!AskReset()||quitting||sessionCleared)return;
  if(!ClearHistory(HistoryPath(),UpdateStatePath())){MessageBox.Show("사냥 기록을 삭제할 수 없어 초기화를 취소했습니다.","CUCKOO");return;}StopDrop();SetManualPause(false);InterruptCount();ResetClocks();priorDrop=new DropState();huntStarted=false;battles=0;measuredBattles=0;totalBattleSeconds=0;StartDrop();Invalidate();
  if(opacitySettings!=null)opacitySettings.Invalidate();
  }finally{askingReset=false;}
 }
 const string Homepage="https://cuckoo-patch.mattetiger8192.chatgpt.site/";
 static void OpenHomepage(){
  try{Process.Start(new ProcessStartInfo(Homepage){UseShellExecute=true});}
  catch(Exception e){Log(e.Message);MessageBox.Show("홈페이지를 열 수 없습니다.\n"+Homepage,"CUCKOO");}
 }
 static void DrawHouse(Graphics g,int x,int y,Color ink){
  using(var p=new Pen(ink,2)){
   p.LineJoin=LineJoin.Round;
   g.DrawLines(p,new[]{new Point(x-11,y),new Point(x,y-10),new Point(x+11,y)});
   g.DrawLines(p,new[]{new Point(x-8,y-2),new Point(x-8,y+9),new Point(x-3,y+9),new Point(x-3,y+2),new Point(x+3,y+2),new Point(x+3,y+9),new Point(x+8,y+9),new Point(x+8,y-2)});
  }
 }
 void TrayAction(int k){if(k==0){overlayEnabled=!overlayEnabled;if(!overlayEnabled)Hide();else Tick();}else if(k==1)OpenOpacitySettings();else if(k==2)OpenHomepage();else if(k==3){userExit=true;quitting=true;Close();}}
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
 public TrayPopup(CEX o):base(o,260,312){var w=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(Math.Max(w.Left,Math.Min(Cursor.Position.X-Width,w.Right-Width)),Math.Max(w.Top,Math.Min(Cursor.Position.Y-Height,w.Bottom-Height)));}
 Rectangle Item(int i){return new Rectangle(8,i==3?248:76+i*53,244,48);}
 int Hit(Point p){p=Logical(p);for(int i=0;i<4;i++)if(Item(i).Contains(p))return i;return -1;}
 protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Setup(g);Txt(g,"CUCKOO",16,Ink,20,23,true);RightText(g,"v"+CexUpdate.CurrentVersion,12,Muted,240,25);Line(g,66,8,252);Line(g,239,8,252);
 string[] labels={owner.overlayEnabled?"오버레이 숨기기":"오버레이 표시","설정 · 드랍기록","홈페이지 이동","CUCKOO 완전 종료"};
 for(int i=0;i<4;i++){var r=Item(i);Color itemInk=i==3?Color.FromArgb(239,119,119):i==2?Accent:Ink;if(hover==i)Fill(g,r,i==3?Color.FromArgb(65,40,44):i==2?Selected:PanelColor);int y=r.Y+24;using(var p=new Pen(itemInk,1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;
 if(i==0){g.DrawEllipse(p,20,y-6,16,12);g.DrawEllipse(p,25,y-3,6,6);if(owner.overlayEnabled)g.DrawLine(p,19,y-9,37,y+9);}
 else if(i==1){g.DrawEllipse(p,20,y-8,16,16);g.DrawEllipse(p,25,y-3,6,6);for(int k=0;k<8;k++){double t=k*Math.PI/4;g.DrawLine(p,28+(float)Math.Cos(t)*8,y+(float)Math.Sin(t)*8,28+(float)Math.Cos(t)*10,y+(float)Math.Sin(t)*10);}}

 else if(i==2){DrawHouse(g,28,y,Accent);Txt(g,"↗",17,Accent,217,y-13);}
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
 public SettingsWindow(CEX o):base(o,520,947){Text="CUCKOO 설정";o.ReadLogin(false);Icon=o.Icon;search=new TextBox{Visible=false,Bounds=new Rectangle((int)(24*scale),(int)(150*scale),(int)(472*scale),(int)(32*scale)),Font=new Font("Malgun Gothic",14,FontStyle.Bold)};Controls.Add(search);search.TextChanged+=(a,b)=>{scroll=0;Invalidate();};try{var p=File.ReadAllText(SettingsPos()).Split(',');var loc=new Point(int.Parse(p[0]),int.Parse(p[1]));var w=Screen.FromPoint(loc).WorkingArea;Location=new Point(Math.Max(w.Left,Math.Min(loc.X,w.Right-Width)),Math.Max(w.Top,Math.Min(loc.Y,w.Bottom-Height)));}catch{}try{foreach(string l in File.ReadAllLines(Path.Combine(CEX.PackageRoot,"thumbs","index.tsv"))){var p=l.Split('\t');if(p.Length==2)paths[Norm(p[0])]=p[1];}}catch{}refresh.Interval=1000;refresh.Tick+=(a,b)=>{Invalidate();};refresh.Start();FormClosed+=(a,b)=>{try{File.WriteAllText(SettingsPos(),Location.X+","+Location.Y);}catch{}refresh.Dispose();resetTip.Dispose();foreach(var im in images.Values)im.Dispose();};}
 static string Norm(string n){return System.Text.RegularExpressions.Regex.Replace(n.Normalize(System.Text.NormalizationForm.FormKC),@"\s+","");}
 string SettingsPos(){return Path.Combine(Path.GetDirectoryName(owner.PrefPath()),"settings-position.txt");}
 Image Img(string name){string p;Image im;if(!paths.TryGetValue(Norm(name),out p)){foreach(string suffix in new[]{"(土)","(水)","(火)","(風)","(雷)"})if(paths.TryGetValue(Norm(name)+suffix,out p))break;if(p==null)return null;}if(images.TryGetValue(p,out im))return im;try{using(var src=Image.FromFile(Path.Combine(CEX.PackageRoot,"thumbs",p)))im=new Bitmap(src);images[p]=im;return im;}catch{return null;}}
 void Section(Graphics g,int y,int h,string title){Fill(g,new Rectangle(24,y,472,h),Color.FromArgb(30,33,37),12);Fill(g,new Rectangle(32,y+10,4,17),Accent,4);Txt(g,title,16,Ink,43,y+7,true);}
 void Choice(Graphics g,Rectangle r,string t,bool sel){Fill(g,r,sel?Selected:PanelColor);Center(g,t,r,sel?Accent:Ink);}
 protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Setup(g);Fill(g,new Rectangle(24,22,46,46),Selected);using(var p=new Pen(Accent,2)){for(int i=0;i<3;i++){int y=34+i*10;g.DrawLine(p,35,y,59,y);g.DrawEllipse(p,39+i%2*9,y-3,6,6);}}Txt(g,"CUCKOO 설정",22,Ink,82,21,true);Txt(g,"v"+CexUpdate.CurrentVersion,13,Muted,83,50);using(var p=new Pen(owner.overlayEnabled?Accent:Muted,1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawEllipse(p,386,32,22,14);g.DrawEllipse(p,394,36,6,6);if(!owner.overlayEnabled)g.DrawLine(p,385,29,409,49);}using(var p=new Pen(Color.FromArgb(224,119,119),1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawLine(p,431,32,449,32);g.DrawLine(p,437,29,443,29);g.DrawRectangle(p,434,32,12,15);g.DrawLine(p,438,36,438,43);g.DrawLine(p,442,36,442,43);}using(var p=new Pen(Muted,2)){g.DrawLine(p,478,32,490,44);g.DrawLine(p,490,32,478,44);}
 Fill(g,new Rectangle(246,21,36,36),Selected);DrawHouse(g,264,39,Accent);
 Fill(g,new Rectangle(290,21,36,36),Selected);
 using(var pen=new Pen(Accent,1.6f)){g.DrawRectangle(pen,298,32,23,15);for(int i=0;i<4;i++)g.DrawLine(pen,302+i*5,36,302+i*5,39);g.DrawLine(pen,303,43,316,43);}using(var b=new SolidBrush(owner.MeasurementPaused()?owner.Gold():Accent)){if(owner.MeasurementPaused()){g.FillRectangle(b,342,30,5,19);g.FillRectangle(b,351,30,5,19);}else g.FillPolygon(b,new[]{new Point(342,29),new Point(342,49),new Point(358,39)});}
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
 DrawVolume(g);
 Section(g,645,294,"기타 설정");
 string[] other={"본클라 활성화","클라이언트 위치 자동 복원","비활성화 시 오버레이 자동 숨기기","백칠퀘 알림","주막 임무 완료 알림","주막 임무 사전 알림","전투 시간만 집계","Windows 시작 시 자동 실행","쿠쿠 종료 시 사냥 기록 자동 삭제","알림음"};
 bool[] active={owner.cycleEnabled,owner.restoreEnabled,owner.hideInactive,owner.baekchilEnabled,owner.innAlerts,owner.advanceEnabled,owner.battleOnly,owner.loginEnabled,owner.deleteOnExit,!owner.muteAlerts};
 for(int i=0;i<other.Length;i++){
  var button=SettingButton(i);
  if(i==5&&owner.advanceEnabled)Fill(g,new Rectangle(30,button.Y,372,24),Selected,8);
  Txt(g,other[i],14,Ink,36,button.Y+2);
  Choice(g,button,active[i]?"ON":"OFF",active[i]);
 }
 Txt(g,"금·일 0시 또는 첫 실행",12,Muted,156,SettingButton(3).Y+3);
 int ay=SettingButton(5).Y;
 Choice(g,AdvanceButton(-1),"−",false);
 Center(g,Convert.ToString(owner.advanceHours),new Rectangle(265,ay,40,24),Ink,14);
 Choice(g,AdvanceButton(1),"+",false);
 Txt(g,"시간 전",13,Ink,344,ay+2);
 if(owner.cycleEnabled)Choice(g,MainButton(),"바로 호출",false);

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
 static readonly Rectangle PreviewBox=new Rectangle(366,569,118,28),VolumeTrack=new Rectangle(50,600,420,28);
 bool volumeDrag;
 int volumeStart;
 void UpdateVolume(int x){owner.alertVolume=VolumeFromX(x);Invalidate();}
 void FinishVolume(){
  if(!volumeDrag)return;
  volumeDrag=false;
  if(owner.alertVolume!=volumeStart&&!owner.SavePrefs()){
   owner.alertVolume=volumeStart;
   MessageBox.Show("알림음 볼륨을 저장하지 못했습니다.","CUCKOO");
  }
  Invalidate();
 }
 protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)FinishVolume();}
 protected override void OnFormClosing(FormClosingEventArgs e){FinishVolume();base.OnFormClosing(e);}
 void DrawVolume(Graphics g){
  Section(g,562,73,"알림음 볼륨");
  Txt(g,owner.alertVolume+"%",16,Accent,153,569,true);
  Fill(g,PreviewBox,PanelColor);Center(g,"▶ 미리 듣기",PreviewBox,owner.alertVolume==0?Muted:Ink,14);
  int end=60+4*owner.alertVolume;
  Fill(g,new Rectangle(60,611,400,6),Color.FromArgb(79,86,95),6);
  if(end>60)Fill(g,new Rectangle(60,611,end-60,6),Accent,Math.Min(6,end-60));
  using(var b=new SolidBrush(Accent))g.FillEllipse(b,end-8,606,16,16);
  using(var pen=new Pen(Ink,1.6f)){
   foreach(int x in new[]{36,468})
    g.DrawPolygon(pen,new[]{new Point(x,611),new Point(x+4,611),new Point(x+10,605),new Point(x+10,623),new Point(x+4,617),new Point(x,617)});
   g.DrawArc(pen,474,608,9,12,-60,120);g.DrawArc(pen,472,605,15,18,-56,112);
  }
 }
 int dragMetric=-1,overMetric=-1;
 static Rectangle DropModeButton(bool kinds){return new Rectangle(kinds?352:220,510,128,32);}
 static Rectangle MetricCell(int i){return new Rectangle(36+i%3*151,404+i/3*34,144,30);}
 static Rectangle AdvanceButton(int direction){return new Rectangle(direction<0?232:305,SettingButton(5).Y,33,24);}
 static Rectangle MainButton(){return new Rectangle(294,SettingButton(0).Y,104,24);}
 static Rectangle SettingButton(int i){return new Rectangle(410,676+i*26,74,24);}
 static int MetricAt(Point pt){for(int i=0;i<MetricNames.Length;i++)if(MetricCell(i).Contains(pt))return i;return -1;}
 void Slide(int x){owner.SetOpacityPercent(Math.Max(20,Math.Min(100,((20+(int)Math.Round((x-36)*80.0/448)+2)/5)*5)));Invalidate();}
 protected override void OnMouseDown(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;Point p=Logical(e.Location);if(new Rectangle(464,16,40,48).Contains(p)){closePressed=true;Capture=true;return;}if(new Rectangle(420,16,40,48).Contains(p)){resetPressed=true;Capture=true;return;}if(new Rectangle(376,16,40,48).Contains(p)){eyePressed=true;Capture=true;return;}if(new Rectangle(244,16,40,48).Contains(p)){OpenHomepage();return;}if(new Rectangle(288,16,40,48).Contains(p)){owner.AssignKey();Invalidate();return;}if(new Rectangle(332,16,40,48).Contains(p)){owner.TogglePause();Invalidate();return;}if(p.Y<80){windowDrag=true;windowOffset=e.Location;Capture=true;return;}if(p.Y>=88&&p.Y<=130){tab=p.X<180?0:p.X<340?1:2;scroll=0;search.Visible=tab==2;Invalidate();return;}foreach(var hit in editHits)if(hit.Key.Contains(p)){owner.EditPrice(hit.Value.name,hit.Value.subtotal/Math.Max(1,hit.Value.quantity));Invalidate();return;}if(tab==2)return;if(tab==1){if(p.Y>=372&&p.Y<=404&&p.X>=280){sort=Math.Min(2,(p.X-280)/73);scroll=0;Invalidate();}return;}
 if(p.Y>=176&&p.Y<202){dragging=true;Capture=true;Slide(p.X);return;}if(p.Y>=202&&p.Y<234&&p.X>=36&&p.X<484){owner.SetOpacityPercent(40+Math.Min(3,(p.X-36)/114)*20);}else if(p.Y>=236&&p.Y<=272&&p.X>420)owner.SetOpacityPercent(100);else if(p.Y>=318&&p.Y<=350&&p.X>=36&&p.X<484){int n=p.X<260?0:2;owner.positionMode=n;if(n==2){owner.freePosition=owner.Location;owner.freeSaved=true;}owner.EnsureClickThrough();owner.SavePrefs();owner.Tick();}else if(MetricAt(p)>=0){
  int index=MetricAt(p);
  if(p.X-MetricCell(index).X<25){
   int mask=owner.displayMask^(1<<(owner.metricOrder[index]-48));
   if(mask!=0){owner.displayMask=mask;owner.SavePrefs();owner.Invalidate();}
  }else{dragMetric=overMetric=index;Capture=true;}
 }else if(PreviewBox.Contains(p))Ring(owner.alertVolume);
 else if(VolumeTrack.Contains(p)){volumeStart=owner.alertVolume;volumeDrag=true;Capture=true;UpdateVolume(p.X);return;}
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
 else if(SettingButton(4).Contains(p)||SettingButton(5).Contains(p)||SettingButton(9).Contains(p)||
         AdvanceButton(-1).Contains(p)||AdvanceButton(1).Contains(p)){
  string old=owner.FormatPrefs();
  if(SettingButton(4).Contains(p))owner.innAlerts=!owner.innAlerts;
  else if(SettingButton(5).Contains(p))owner.advanceEnabled=!owner.advanceEnabled;
  else if(SettingButton(9).Contains(p))owner.muteAlerts=!owner.muteAlerts;
  else owner.advanceHours=Math.Max(1,Math.Min(99,owner.advanceHours+(AdvanceButton(1).Contains(p)?1:-1)));
  if(!owner.SavePrefs()){owner.ParsePrefs(old);MessageBox.Show("알림 설정을 저장하지 못했습니다.","CUCKOO");}
 }
 else if(SettingButton(6).Contains(p)){owner.SelectBattleTime(!owner.battleOnly);owner.SavePrefs();owner.Invalidate();}
 else if(SettingButton(7).Contains(p))owner.ChangeLogin(!owner.loginEnabled);
 else if(SettingButton(8).Contains(p))owner.ToggleClearOnExit();
 Invalidate();}
 protected override void OnMouseMove(MouseEventArgs e){if(volumeDrag){UpdateVolume(Logical(e.Location).X);return;}if(dragMetric>=0){overMetric=MetricAt(Logical(e.Location));Invalidate();return;}if(windowDrag){Location=new Point(Cursor.Position.X-windowOffset.X,Cursor.Position.Y-windowOffset.Y);}else if(dragging)Slide(Logical(e.Location).X);else{Point p=Logical(e.Location);int hit=new Rectangle(420,16,40,48).Contains(p)?1:new Rectangle(376,16,40,48).Contains(p)?2:new Rectangle(244,16,40,48).Contains(p)?3:new Rectangle(288,16,40,48).Contains(p)?4:0;if(hit!=tipShown){tipShown=hit;resetTip.Hide(this);if(hit!=0)resetTip.Show(hit==3?"홈페이지 이동":hit==4?"단축키 설정":hit==1?"사냥 및 상재 기록 초기화":owner.overlayEnabled?"오버레이 숨기기":"오버레이 표시",this,e.X,e.Y+18,1800);}Cursor=hit!=0||(tab==0&&(PreviewBox.Contains(p)||VolumeTrack.Contains(p)))?Cursors.Hand:Cursors.Default;}}
 protected override void OnMouseUp(MouseEventArgs e){
 if(volumeDrag){FinishVolume();Capture=false;return;}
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
  using(var f=FitFont(g,vals[i],w-8,25))using(var b=new SolidBrush(i==0?tone:i==6?Color.FromArgb(133,223,155):(i>=4||(i==1&&ShowPausedTime()))?Gold():Color.White))
   g.DrawString(vals[i],f,b,new RectangleF(slot*w,39,w,35),fmt);
 }
 }
 if((displayMask&1)==0)return;
 var rect=new Rectangle(16,82,logicalWidth-32,13);using(var p=Rounded(rect,8))using(var b=new SolidBrush(Color.FromArgb(53,57,66))){g.FillPath(b,p);if(hasValue&&ratio>0){g.SetClip(p);using(var fill=new SolidBrush(tone))using(var fp=Rounded(new Rectangle(16,82,Math.Max(8,(int)((logicalWidth-32)*ratio)),13),8))g.FillPath(fill,fp);g.ResetClip();}}
 }
 protected override void OnFormClosing(FormClosingEventArgs e){if(!quitting && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;ShowInTaskbar=false;return;}base.OnFormClosing(e);}
 protected override void OnFormClosed(FormClosedEventArgs e){ReleaseResetKey();if(pauseRegistered)UnregisterHotKey(Handle,902);if(cycleRegistered)UnregisterHotKey(Handle,901);keyTimer.Stop();timer.Stop();if(alertWindow!=null)alertWindow.Dispose();FinishHistory();StopDrop();if(opacitySettings!=null)opacitySettings.Close();tray.Visible=false;tray.Dispose();base.OnFormClosed(e);}
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.ExStyle=(cp.ExStyle | 0x00000080 | 0x08000000 | 0x00080000 | 0x00000020) & ~0x00040000; return cp; } }
 protected override void WndProc(ref Message m){
  if(m.Msg==EndSessionMessage&&ShouldClearSession(m.Msg,m.WParam,m.LParam))
   ClearSession(HistoryPath(),UpdateStatePath());
  if(m.Msg==0x0312&&m.WParam.ToInt32()==ResetKeyId){ResetMessage(m.LParam);return;}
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
 void RefreshOverlay(){if(!Visible)return;string state=String.Join("|",new string[]{hasValue.ToString(),ratio.ToString("R",System.Globalization.CultureInfo.InvariantCulture),HuntText(),AverageText(),battles.ToString(),dropTotal.ToString(),hourly.ToString(),hourlyMinute==0?"0":"1",ShowPausedTime().ToString(),displayMask.ToString(),metricOrder,DropText(showDropKinds),innText,Width.ToString(),Height.ToString(),uiScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture)});if(state!=lastOverlayPaintState){lastOverlayPaintState=state;Invalidate();}}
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
 void Tick(){bool canShowAlerts=false;try{
 PollInn();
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

 canShowAlerts=Visible&&overlayEnabled;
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
 }catch(Exception ex){Status("Capture error: "+ex.Message);if(trackedGame==IntPtr.Zero||!IsWindow(trackedGame)){Hide();InterruptCount();}else CaptureUnavailable();Hold();}finally{if(!quitting&&!IsDisposed){Checkpoint();ProcessAlerts(canShowAlerts&&Visible);}}}
}

internal static class CexUpdate {
 // The release workflow reads the first literal Version constructor.
 internal static readonly Version CurrentVersion = new Version("0.7.21");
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
 // Only approved release binaries can be removed. Never search the profile or subfolders.
 static readonly System.Collections.Generic.HashSet<string> PreviousReleases=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal){
  "f6055f424e5d013aa8dd84a350e5cc2dddfa9117ff5f082b8a981635abc29565", // 0.7.0
  "e7da28a7a47ee79b90072a157bc406610c8cb95856b7e6e0841828a30c280495", // 0.7.1
  "d659ed4369018b3722c4a9815c2c4e719c41c693103020a9c385830e230f8dd2", // 0.7.2
  "c60190f86aa121bd491be3257925b0bc06671b508a51712e3d61289a7b8e70c8", // 0.7.3
  "6cb27e1bac53bc35a536cafbf400729bb6c7659a85e3e8105f2dde398186ee23", // 0.7.4
  "bac7a1b0f9e12b9125a2549016b8b4d90f2cba051f8365cc12ba18425325396b", // 0.7.5
  "24756f87036232324c27ca735ace9dfd23f391e6ad64a48fa3025747eef5c23c", // 0.7.6
  "d56388c777c1cf4a674c1ebf510fa220857741e290769ee3394134ec2f591d35", // 0.7.7
  "21352145a1fc276c814b12b377c448f58b38e383dd7b8f57f94c03d3a3674578", // 0.7.8
  "3a07fdaec9b85b78136643a3b77de673ae044b9137da9b4c5b5c175e4606cf0e", // 0.7.9
  "5828733bc0d2468187569f72f1e134e7419db60f84d0a2f17a6483942f372a8c", // 0.7.10
  "f9ef4527b4fcb834283f6c75650d41dc2ca601b0429a0e979f489cf4980975f5", // 0.7.11
  "5b09b700ecb147f9a55a2ad95f93b8f77b2ec4c96506fd478b56f6b3c4895376", // 0.7.12
  "6e0a3c23ba24d4d6f8df90d5714528f55c05114b8c63d181702df4fe2c0288a6", // 0.7.13
  "baf318458a67e74aaaa2d3ef56990d52b2492c3682301e306d2c62afb70cedb1", // 0.7.14
  "c9ec0890b0e39cffe11859b252bb37eac3a22d2f03939daf3ad618e64619a986", // 0.7.15
  "4926bf7fd2f75ab7dd8ff076563c3dec2b233b8b9f16fee571eb8e9129002afe", // 0.7.16
  "14ad0aea1d9a6e431d9763dfea7d0b5317c35c71fd125a6aa2438ac51e53148a", // 0.7.17
  "04e26ab966ca2effda649a2a421fd595ac6b46f4ef7cd5fb89dcd32c01d13ac4", // 0.7.18
  "1ce80b73377d6759edd731928366c123f81270f9f91a3b57c65a6993b0fc0947", // 0.7.19
  "83e2b8ccdb223592492be61311fb6905acc2d2e39d6e11f4b145744d350056b5", // 0.7.20
 };
 [StructLayout(LayoutKind.Sequential)]
 struct NativeInfo{
  public uint attributes;
  public System.Runtime.InteropServices.ComTypes.FILETIME creation,access,write;
  public uint volume,sizeHigh,sizeLow,links,indexHigh,indexLow;
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,out NativeInfo info);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,int kind,ref byte delete,uint size);
 internal static bool IsReplacementName(string name){
  return System.Text.RegularExpressions.Regex.IsMatch(name,@"\ACUCKOO\.exe~RF[0-9a-f]{8}\.TMP\z",
   System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 }
 internal static int CleanReplacements(string exe,System.Collections.Generic.HashSet<string> releases){
  if(Environment.OSVersion.Platform!=PlatformID.Win32NT||!String.Equals(Path.GetFileName(exe),"CUCKOO.exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(exe))return 0;
  string folder=Path.GetDirectoryName(exe);
  if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return 0;
  int removed=0;
  foreach(string path in Directory.EnumerateFiles(folder,"CUCKOO.exe~RF*.TMP",SearchOption.TopDirectoryOnly)){
   if(!IsReplacementName(Path.GetFileName(path)))continue;
   try{
    // GENERIC_READ | DELETE, no sharing, OPEN_EXISTING, OPEN_REPARSE_POINT.
    // Check and remove through the same handle so a name swap cannot redirect deletion.
    using(var file=CreateFileW(path,0x80010000,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
     if(file.IsInvalid)continue;
     NativeInfo info;
     if(!GetFileInformationByHandle(file,out info)||info.links!=1||
        ((FileAttributes)info.attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.ReadOnly|FileAttributes.System))!=0||
        info.sizeHigh!=0||info.sizeLow==0||info.sizeLow>536870912)continue;
     using(var input=new FileStream(file,FileAccess.Read,65536,false))
     using(var sha=System.Security.Cryptography.SHA256.Create()){
      string digest=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
      if(!releases.Contains(digest))continue;
      byte delete=1;
      if(SetFileInformationByHandle(file,4,ref delete,1))removed++; // FileDispositionInfo
     }
    }
   }catch(IOException){}catch(UnauthorizedAccessException){}
  }
  return removed;
 }
 public static void ScheduleReplacementCleanup(){
  string exe=Application.ExecutablePath;
  System.Threading.ThreadPool.QueueUserWorkItem(delegate{
   try{CleanReplacements(exe,PreviousReleases);}catch(Exception e){Log(e);}
  });
 }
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
   checkedDay=null;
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
  string path = Path.Combine(folder, "baekchil-banner-last.txt");
  if (File.Exists(path) && File.ReadAllText(path).Trim() == day) return;

  // Mark only a displayed banner. A failed display is eligible for retry.
  notify("백칠퀘");
  checkedDay=localTime.Date;
  File.WriteAllText(path,day);
 }
}

internal sealed class InnTimer {
 readonly string path;
 long due;
 bool notified;
 bool advanceSent;
 public bool IsComplete(DateTime utc){return due!=0&&due<=utc.Ticks;}
 public bool InWindow(DateTime utc,int hours){
  return hours>=1&&hours<=99&&due>utc.Ticks&&due-utc.Ticks<=hours*TimeSpan.TicksPerHour;
 }
 public void PollAdvance(DateTime utc,int hours,Action<string> notify){
  if(advanceSent||!InWindow(utc,hours))return;
  int seconds=(int)Math.Ceiling((due-utc.Ticks)/(double)TimeSpan.TicksPerSecond);
  string left=hours*3600-seconds<2?hours+"시간":Text(utc);
  notify("주막 임무 완료까지 "+left+"!");
  Save(due,false,true);
 }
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
   due=ticks;notified=updateRestart && parts[1]=="1";advanceSent=parts[1]=="2";
  }
 }
 // Keep the two-column timer format. 0 pending, 1 completed, 2 advance sent.
 void Save(long next,bool sent,bool advance=false){
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  string temp=path+".tmp";
  File.WriteAllText(temp,next+","+(sent?"1":advance?"2":"0"));
  if(File.Exists(path))File.Replace(temp,path,null);
  else File.Move(temp,path);
  due=next;notified=sent;advanceSent=advance;
 }
 public void Observe(int remaining,DateTime utc){
  if(remaining==InnReader.Clear){if(due!=0)Save(0,false);return;}
  if(remaining<0)return;
  if(remaining==0 && due!=0 && due<=utc.Ticks)return;
  long next=utc.AddSeconds(remaining).Ticks;
  if(remaining>0 && due>utc.Ticks && Math.Abs(next-due)<=TimeSpan.TicksPerSecond)return;
  Save(next,false,advanceSent&&remaining>0&&due>utc.Ticks&&next<=due+TimeSpan.TicksPerMinute);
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


// Original 1.8 s notification cue, embedded for single-file and offline installs.
internal static class CuckooChime {
 public static byte[] Wave(){
  using(var input=new MemoryStream(Convert.FromBase64String(String.Concat(Parts))))
  using(var zip=new System.IO.Compression.GZipStream(input,System.IO.Compression.CompressionMode.Decompress))
  using(var output=new MemoryStream()){zip.CopyTo(output);return output.ToArray();}
 }
 static readonly string[] Parts={
  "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",
 };
}
