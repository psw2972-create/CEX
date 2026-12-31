using System;
using System.IO;

// Compile with CEX.cs and /main:InnTests. Optional replay reads 5 fps BGRA
// from the 704x448 region at (160,96) of the original 1024x768 recording.
internal static class InnTests {
 static int checks;
 static void Check(bool ok,string name){
  if(!ok)throw new Exception(name);
  checks++;
 }
 static void Replay(){
  var readers=new InnReader[4];
  var starts=new int[4];
  for(int k=0;k<4;k++)readers[k]=new InnReader();
  byte[] data=new byte[704*448*4];
  Stream input=Console.OpenStandardInput();
  int initial=-1,finished=-1,cancelled=-1,resync=-1;
  for(int i=0;i<559;i++){
   int p=0;
   while(p<data.Length){
    int n=input.Read(data,p,data.Length-p);
    if(n==0)throw new EndOfStreamException();
    p+=n;
   }
   for(int k=3;k>=0;k--){
    // Remove trailing portraits for simulated smaller parties. Keep original status markers.
    if(k<3)for(int y=276;y<342;y++)Array.Clear(data,((y-96)*704+535+85*(k+1)-160)*4,64*4);
    int left=readers[k].Read(data,i*200);
    if(left==108000){
     Check((i>=300 && i<310)||(i>=445 && i<455),"start outside submission");
     starts[k]++;
    }
    if(k!=3)continue;
    if(initial<0 && left>0)initial=left;
    if(left==0 && finished<0)finished=i;
    if(left==InnReader.Clear && i>350 && cancelled<0)cancelled=i;
    if(i>=480 && left>0)resync=left;
   }
  }
  for(int k=0;k<4;k++)Check(starts[k]==2,"starts with "+(k+1)+" occupied slots");
  Check(initial==31310,"resume from 8:41:50");
  Check(finished>=175 && finished<185,"accelerated completion");
  Check(cancelled>=365 && cancelled<375,"confirmed cancellation");
  Check(resync>=107990 && resync<=107995,"resync after restart");
 }
 public static void Main(string[] args){
  string folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
  string path=Path.Combine(folder,"inn.txt");
  DateTime now=new DateTime(2026,12,19,0,0,0,DateTimeKind.Utc);
  int sent=0;
  Action send=delegate{sent++;};
  try{
   var timer=new InnTimer(path);
   Check(timer.Text(now)=="--:--:--","no mission");
   timer.Observe(108000,now);
   Check(timer.Text(now)=="30:00:00","over 24 hours");
   timer=new InnTimer(path);
   Check(timer.Text(now.AddSeconds(5))=="29:59:55","restart");
   timer.Observe(104395,now.AddSeconds(5));
   Check(timer.Text(now.AddSeconds(5))=="28:59:55","one hour reduction");
   timer.Observe(100795,now.AddSeconds(5));
   Check(timer.Text(now.AddSeconds(5))=="27:59:55","second reduction");
   timer.Observe(InnReader.Ignore,now.AddSeconds(6));
   timer.Poll(now.AddHours(27),true,send);
   Check(sent==0,"early");
   timer=new InnTimer(path);
   timer.Poll(now.AddHours(29),true,send);
   timer=new InnTimer(path,true);
   timer.Observe(0,now.AddHours(29));
   timer.Poll(now.AddHours(29),true,send);
   Check(sent==1,"offline completion exactly once");
   timer.Observe(120,now.AddHours(30));
   timer.Observe(InnReader.Clear,now.AddHours(30));
   timer=new InnTimer(path);
   timer.Poll(now.AddHours(31),true,send);
   Check(sent==1 && timer.Text(now)=="--:--:--","cancel");
   timer.Observe(3600,now.AddHours(32));
   timer.Observe(0,now.AddHours(32));
   timer.Poll(now.AddHours(32),false,send);
   timer.Poll(now.AddHours(32),true,send);
   Check(sent==1 && timer.Text(now.AddHours(32))=="완료","alerts disabled");
   timer.Observe(31310,now.AddHours(33));
   Check(timer.Text(now.AddHours(33))=="08:41:50","observe running mission");
   DateTime end=now.AddHours(33).AddSeconds(31310);
   bool displayed=false;
   Action alert=delegate{sent++;displayed=true;};
   timer.Poll(end.AddTicks(-1),true,alert);
   Check(!displayed && sent==1,"no early banner");
   timer.Poll(end,true,alert);
   Check(displayed && sent==2,"completion starts banner and notification");

   timer.Observe(0,end.AddSeconds(7));
   timer.Poll(end.AddSeconds(7),true,alert);
   Check(displayed && sent==2,"no duplicate on completion screen");
   displayed=false;
   timer=new InnTimer(path,true);
   timer.Poll(end.AddSeconds(9),true,alert);
   Check(!displayed && sent==2,"updater restart stays quiet");
   timer.Observe(3600,end.AddSeconds(10));
   timer.Observe(0,end.AddSeconds(11));
   timer.Poll(end.AddSeconds(11),true,alert);
   Check(displayed && sent==3,"accelerated completion");
   displayed=false;
   timer=new InnTimer(path);
   timer.Observe(60,end.AddMinutes(1));
   timer.Poll(end.AddMinutes(2),false,alert);
   Check(!displayed && sent==3,"mute suppresses both alerts");
   Check(!InnTimer.IsUpdateRestart(new[]{"CUCKOO.exe"}),"normal launch");
   Check(InnTimer.IsUpdateRestart(new[]{"CUCKOO.exe","--updated","temp"}),"updated");
   Check(InnTimer.IsUpdateRestart(new[]{"CUCKOO.exe","--skip-update"}),"rollback");
   timer=new InnTimer(path);
   timer.Poll(end.AddMinutes(3),true,alert);
   timer.Poll(end.AddMinutes(4),true,alert);
   Check(sent==4 && displayed,"normal launch reminds once");
   timer=new InnTimer(path);
   timer.Poll(end.AddMinutes(5),true,alert);
   Check(sent==5,"repeat manual launch after notified");
   timer=new InnTimer(path);
   timer.Poll(end.AddMinutes(6),false,alert);
   Check(sent==5,"disabled on launch");
   timer.Observe(60,end.AddMinutes(7));
   timer=new InnTimer(path);
   timer.Poll(end.AddMinutes(7),true,alert);
   Check(sent==5,"running on launch");
   timer=new InnTimer(path,true);
   timer.Poll(end.AddMinutes(8),true,alert);
   Check(sent==6,"completion during update");
   timer.Observe(InnReader.Clear,end.AddMinutes(9));
   timer=new InnTimer(path);
   timer.Poll(end.AddMinutes(10),true,alert);
   Check(sent==6,"cleared mission stays quiet");
   var a=new InnTimer(Path.Combine(folder,"advance.txt"));
   int early=0;
   string caption="";
   Action<string> warn=delegate(string msg){early++;caption=msg;};
   a.Observe(10800,now);
   a.PollAdvance(now.AddMinutes(59),2,warn);
   Check(early==0,"before lead time");
   a.PollAdvance(now.AddHours(1),2,warn);
   Check(early==1&&caption=="주막 임무 완료까지 2시간!","exact threshold");
   a=new InnTimer(Path.Combine(folder,"advance.txt"),true);
   a.PollAdvance(now.AddHours(1),2,warn);
   a.Observe(1800,now.AddHours(1));
   a.PollAdvance(now.AddHours(1),1,warn);
   Check(early==1,"once despite restart and reduction");
   a.PollAdvance(now.AddHours(2),1,warn);
   Check(early==1,"no stale warning when complete");
   a.Poll(now.AddHours(2),true,send);
   Check(sent==7,"completion independent of warning");
   a.Observe(3600,now.AddHours(3));
   a.PollAdvance(now.AddMinutes(195),1,warn);
   Check(early==2&&caption.Contains("00:45:00"),"real time remaining on deferred delivery");
   a.Observe(InnReader.Clear,now.AddHours(3));
   a.PollAdvance(now.AddHours(3),2,warn);
   Check(early==2,"cancel clears warning");
   a.Observe(600,now.AddHours(4));
   a.PollAdvance(now.AddHours(4),1,warn);
   Check(early==3,"new mission resets warning");
   if(args.Length>0 && args[0]=="--replay")Replay();
   Console.WriteLine("PASS: "+checks);
  }finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
 }
}
