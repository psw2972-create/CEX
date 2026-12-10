using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
public class CEX : Form {
 NotifyIcon tray; bool quitting=false, overlayEnabled=true;
 Rectangle region; Timer timer=new Timer(); double ratio=0; bool hasValue=false;
 int battles=0; Stopwatch missingTime=new Stopwatch(); bool fieldSeen=false, pendingBattle=false;
 IntPtr trackedGame=IntPtr.Zero;
 Stopwatch huntTime=new Stopwatch(); bool huntStarted=false; long idleSince=-1;

 int measuredBattles=0; double totalBattleSeconds=0; long battleStart=-1,lastBattleFrame=-1; bool battleInterrupted=false;
 string AverageText(){return measuredBattles==0?"--":Math.Round(totalBattleSeconds/measuredBattles,MidpointRounding.AwayFromZero).ToString("0")+"초";}
 static readonly int[,] BattleSamples=new int[,] {{82,38,60,34,11},{82,43,89,54,16},{82,48,23,8,0},{82,53,118,94,14},{82,58,34,14,0},{87,38,71,45,22},{87,43,186,155,46},{87,48,92,84,0},{87,53,53,16,0},{87,58,128,96,54},{92,38,53,29,3},{92,43,178,165,17},{92,48,20,5,0},{92,53,29,1,0},{92,58,56,39,0},{97,38,48,27,0},{97,43,175,150,50},{97,48,20,0,9},{97,53,72,48,11},{97,58,65,48,9},{102,38,12,3,0},{102,43,36,19,0},{102,48,44,22,0},{102,53,204,157,64},{102,58,0,4,0},{107,38,61,22,19},{107,43,53,18,0},{107,48,78,34,8},{107,53,62,16,0},{107,58,20,0,0},{112,38,221,226,183},{112,43,209,188,163},{112,48,211,198,166},{112,53,219,192,160},{112,58,210,188,141},{117,38,45,52,107},{117,43,4,65,145},{117,48,5,11,32},{117,53,109,170,243},{117,58,0,11,78},{122,38,0,23,81},{122,43,90,192,226},{122,48,88,203,239},{122,53,80,160,211},{122,58,68,171,223},{127,38,1,29,83},{127,43,122,209,246},{127,48,0,15,81},{127,53,42,105,166},{127,58,84,161,213},{132,38,53,89,161},{132,43,96,214,227},{132,48,39,123,204},{132,53,17,105,178},{132,58,7,75,159},{137,38,0,0,25},{137,43,0,0,8},{137,48,0,34,105},{137,53,78,180,235},{137,58,0,4,13},{142,38,21,12,0},{142,43,17,0,0},{142,48,22,0,0},{142,53,26,0,0},{142,58,18,0,0},{147,38,69,37,5},{147,43,51,33,0},{147,48,51,33,0},{147,53,49,31,0},{147,58,53,34,0},{152,38,67,41,29},{152,43,125,75,58},{152,48,48,26,6},{152,53,153,111,89},{152,58,32,8,0},{157,38,41,10,0},{157,43,157,133,82},{157,48,90,51,19},{157,53,41,11,0},{157,58,190,147,130},{162,38,39,9,0},{162,43,174,140,97},{162,48,36,14,0},{162,53,121,91,63},{162,58,168,141,107},{167,38,84,53,41},{167,43,184,156,118},{167,48,80,56,34},{167,53,134,101,76},{167,58,28,15,0},{172,38,27,0,1},{172,43,31,14,0},{172,48,91,60,37},{172,53,139,103,81},{172,58,4,0,0}};
 bool BattleClockVisible(IntPtr h,PT pt,double sx,double sy){
 Rectangle a=new Rectangle(pt.X,pt.Y,Math.Max(1,(int)Math.Round(180*sx)),Math.Max(1,(int)Math.Round(70*sy)));
 if(Visible&&Bounds.IntersectsWith(a))return false;
 foreach(int x in new int[]{20,90,165}){PT q=new PT(){X=pt.X+(int)(x*sx),Y=pt.Y+(int)(40*sy)};if(GetAncestor(WindowFromPoint(q),2)!=h)return false;}
 using(var raw=new Bitmap(a.Width,a.Height))using(var b=new Bitmap(180,70)){
 using(var g=Graphics.FromImage(raw))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 using(var g=Graphics.FromImage(b)){g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(raw,new Rectangle(0,0,180,70));}
 int hits=0;for(int i=0;i<BattleSamples.GetLength(0);i++){Color c=b.GetPixel(BattleSamples[i,0],BattleSamples[i,1]);int d=Math.Abs(c.R-BattleSamples[i,2])+Math.Abs(c.G-BattleSamples[i,3])+Math.Abs(c.B-BattleSamples[i,4]);if(d<105)hits++;}
 return hits>=BattleSamples.GetLength(0)*0.70;
 }}
 static readonly int[,] ResultSamples=new int[,] {{10,18,87,47,47},{14,18,88,50,48},{18,18,78,48,42},{22,18,100,89,74},{26,18,137,126,110},{30,18,202,191,173},{34,18,204,192,175},{42,18,193,183,166},{46,18,193,183,167},{218,18,212,200,179},{222,18,217,205,187},{226,18,183,171,152},{230,18,181,173,151},{234,18,172,163,144},{238,18,119,111,95},{242,18,16,2,0},{246,18,107,69,62},{250,18,82,45,38},{10,23,86,45,43},{14,23,88,51,49},{18,23,52,22,16},{26,23,111,102,88},{30,23,182,174,158},{34,23,197,188,172},{38,23,201,191,174},{42,23,152,142,125},{46,23,178,168,152},{218,23,207,196,177},{222,23,207,196,176},{226,23,184,173,153},{230,23,147,135,118},{234,23,147,136,120},{238,23,137,126,112},{242,23,32,13,3},{246,23,89,50,44},{250,23,97,59,53},{10,28,78,36,35},{14,28,91,56,51},{18,28,88,60,53},{22,28,97,88,75},{30,28,180,172,155},{42,28,179,169,152},{46,28,186,176,160},{218,28,214,204,185},{222,28,192,183,162},{226,28,207,198,177},{230,28,200,189,171},{234,28,142,130,115},{238,28,123,111,98},{242,28,23,4,0},{246,28,85,46,39},{250,28,93,54,49},{10,33,79,37,38},{14,33,103,68,63},{18,33,51,23,16},{22,33,87,79,66},{26,33,141,133,119},{34,33,169,160,144},{38,33,181,171,155},{218,33,187,174,157},{222,33,179,166,149},{226,33,210,197,180},{234,33,165,154,137},{238,33,136,125,110},{242,33,15,0,0},{246,33,81,42,36},{250,33,92,53,48},{10,38,90,49,50},{14,38,88,51,47},{18,38,75,45,39},{22,38,76,68,55},{34,38,169,159,143},{42,38,169,159,143},{46,38,190,180,164},{218,38,221,207,189},{222,38,202,190,172},{226,38,193,180,163},{238,38,124,112,99},{242,38,25,6,0},{246,38,104,65,58},{250,38,93,54,49},{10,43,82,42,42},{14,43,97,60,55},{18,43,62,33,27},{22,43,77,71,57},{30,43,156,146,130},{46,43,188,178,162},{222,43,158,145,128},{226,43,173,161,143},{230,43,178,165,149},{234,43,146,133,118},{238,43,122,110,97},{242,43,17,0,0},{246,43,91,52,46},{250,43,82,44,38},{10,48,74,35,32},{14,48,93,56,52},{18,48,55,25,19},{22,48,70,64,50},{30,48,153,143,127},{34,48,198,188,172},{46,48,184,174,158},{218,48,186,171,152},{222,48,151,137,119},{226,48,186,172,154},{230,48,179,166,149},{234,48,156,143,127},{238,48,97,85,71},{242,48,34,15,3},{246,48,100,61,55},{250,48,91,52,47},{10,53,87,48,45},{14,53,89,52,48},{18,53,62,31,26},{22,53,74,66,54},{26,53,118,109,95},{30,53,153,141,126},{34,53,164,152,137},{42,53,153,143,127},{230,53,149,137,119},{234,53,142,129,113},{238,53,99,87,73},{242,53,17,2,0},{246,53,91,52,46},{250,53,88,50,44},{10,58,83,46,43},{14,58,94,59,54},{18,58,54,26,20},{22,58,73,63,54},{30,58,146,134,117},{218,58,158,144,125},{222,58,211,197,179},{230,58,156,142,125},{238,58,106,94,80},{242,58,44,26,14},{246,58,102,65,58},{250,58,75,39,33},{10,63,95,54,51},{14,63,89,54,49},{18,63,48,20,14},{34,63,140,127,110},{38,63,148,135,118},{42,63,171,158,141},{46,63,165,154,136},{218,63,121,106,89},{222,63,145,131,113},{230,63,191,177,159},{234,63,134,120,103},{238,63,134,121,106},{242,63,24,5,0},{246,63,83,46,39},{250,63,99,63,57},{10,68,70,27,24},{14,68,110,75,70},{18,68,49,18,14},{26,68,120,110,97},{30,68,160,148,131},{38,68,194,182,165},{46,68,157,146,128},{218,68,142,127,109},{222,68,151,137,119},{234,68,154,140,123},{238,68,93,80,65},{242,68,18,2,0},{246,68,90,53,46},{250,68,78,42,36},{10,73,80,37,34},{14,73,105,70,65},{18,73,54,26,20},{34,73,189,176,159},{38,73,175,162,145},{42,73,149,136,119},{218,73,121,106,89},{222,73,180,166,148},{226,73,158,144,126},{230,73,184,173,154},{234,73,165,154,137},{242,73,21,4,0},{246,73,87,50,43},{250,73,101,65,59},{10,78,78,35,33},{14,78,91,54,50},{18,78,80,55,48},{22,78,89,80,71},{26,78,131,121,109},{34,78,203,190,173},{38,78,200,187,170},{46,78,147,134,117},{226,78,194,180,163},{230,78,203,192,174},{234,78,147,135,119},{238,78,115,105,89},{242,78,10,0,0},{246,78,84,47,40},{250,78,90,54,48},{10,83,81,40,37},{14,83,98,60,56},{18,83,56,31,25},{22,83,92,83,74},{26,83,136,126,114},{30,83,169,156,139},{34,83,221,208,191},{38,83,183,171,154},{42,83,206,193,176},{46,83,154,141,124},{218,83,174,160,143},{222,83,172,158,141},{226,83,221,207,190},{234,83,178,166,150},{238,83,125,115,100},{242,83,18,1,0},{246,83,94,57,50},{250,83,84,48,42}};
 bool resultLatched=false;
 bool ResultVisible(IntPtr h,PT pt,double sx,double sy){
 Rectangle a=new Rectangle(pt.X+(int)Math.Round(380*sx),pt.Y+(int)Math.Round(330*sy),Math.Max(1,(int)Math.Round(270*sx)),Math.Max(1,(int)Math.Round(110*sy)));
 if(Visible&&Bounds.IntersectsWith(a))return false;
 foreach(int x in new int[]{20,135,250}){PT q=new PT(){X=a.X+(int)(x*sx),Y=a.Y+(int)(55*sy)};if(GetAncestor(WindowFromPoint(q),2)!=h){battleInterrupted=true;return false;}}
 using(var raw=new Bitmap(a.Width,a.Height))using(var b=new Bitmap(270,110)){
 using(var g=Graphics.FromImage(raw))g.CopyFromScreen(a.Location,Point.Empty,a.Size);
 using(var g=Graphics.FromImage(b)){g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(raw,new Rectangle(0,0,270,110));}
 int hits=0;for(int i=0;i<ResultSamples.GetLength(0);i++){Color c=b.GetPixel(ResultSamples[i,0],ResultSamples[i,1]);int d=Math.Abs(c.R-ResultSamples[i,2])+Math.Abs(c.G-ResultSamples[i,3])+Math.Abs(c.B-ResultSamples[i,4]);if(d<100)hits++;}
 return hits>=ResultSamples.GetLength(0)*0.82;
 }}
 void ObserveBattleClock(bool clock,bool field,bool result){long now=uptime.ElapsedMilliseconds;
 if(field){battleStart=-1;lastBattleFrame=-1;battleInterrupted=false;resultLatched=false;return;}
 if(result){if(!resultLatched){resultLatched=true;if(battleStart>=0&&!battleInterrupted){totalBattleSeconds+=(now-battleStart)/1000.0;measuredBattles++;}battleStart=-1;lastBattleFrame=-1;}return;}
 if(clock&&!resultLatched){if(battleStart<0){battleStart=now;battleInterrupted=!fieldSeen;}lastBattleFrame=now;}
 }
 void PauseHunt(){huntTime.Stop();idleSince=-1;}
 void BeginHunt(){huntStarted=true;huntTime.Start();idleSince=-1;}
 void UpdateHunt(){if(huntTime.IsRunning && idleSince>=0 && uptime.ElapsedMilliseconds-idleSince>=60000)PauseHunt();}
 string HuntText(){TimeSpan t=huntTime.Elapsed;return string.Format("{0:00}:{1:00}:{2:00}",(long)t.TotalHours,t.Minutes,t.Seconds);}

 void InterruptCount(){resultLatched=false;battleStart=-1;lastBattleFrame=-1;missingTime.Reset();pendingBattle=false;fieldSeen=false;PauseHunt();}
 // Unknown screen is not a battle. Keep the clock running for the normal grace period.
 void CaptureUnavailable(){if(battleStart>=0)battleInterrupted=true;missingTime.Reset();fieldSeen=false;if(huntTime.IsRunning && idleSince<0)idleSince=uptime.ElapsedMilliseconds;Hold();}
 void ObserveGauge(bool found){
 if(!found){if(pendingBattle){BeginHunt();return;}if(fieldSeen){if(!missingTime.IsRunning)missingTime.Start();if(missingTime.ElapsedMilliseconds>=1000&&!pendingBattle){pendingBattle=true;BeginHunt();}}return;}
 if(pendingBattle || (fieldSeen && missingTime.IsRunning && missingTime.ElapsedMilliseconds>=1000)){battles++;if(!pendingBattle)BeginHunt();pendingBattle=false;if(huntTime.IsRunning)idleSince=uptime.ElapsedMilliseconds;}
 missingTime.Reset();fieldSeen=true;
 }
 static void Log(string message){try{string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CEX","Logs");Directory.CreateDirectory(folder);File.AppendAllText(Path.Combine(folder,"runtime.log"),DateTime.Now.ToString("s")+" "+message+Environment.NewLine);}catch{}}
 [STAThread] public static void Main(string[] args){try{if(CexUpdate.Apply(args))return; CexUpdate.Cleanup(args); using(var mutex=new System.Threading.Mutex(false,"Local\\CEX_Overlay")){if(!mutex.WaitOne(0))return; try{if(CexUpdate.Check())return;EnableDpiAwareness();Application.EnableVisualStyles();Application.Run(new CEX());}finally{mutex.ReleaseMutex();}}}catch(Exception ex){Log(ex.ToString());MessageBox.Show(ex.Message,"CEX startup error");}}
 public CEX(){Text="CEX v0.5.34";TopMost=true;ShowInTaskbar=false;Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ClientSize=new Size(1024,98);BackColor=Color.FromArgb(32,32,32);DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
 ResizeOverlay(Width, GetScale(IntPtr.Zero));
 LoadOpacity(); LoadPosition(); LoadTheme();
 tray=new NotifyIcon();tray.Icon=Icon;tray.Text="CEX v0.5.34";tray.Visible=true;
 tray.MouseUp+=(sender,e)=>{if(e.Button==MouseButtons.Right)OpenTrayMenu();};
 tray.MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left)OpenOpacitySettings();};
 timer.Interval=100;timer.Tick+=(s,e)=>Tick();timer.Start();Shown+=(s,e)=>Tick();}

 TrayPopup trayPopup;
 void OpenTrayMenu(){if(trayPopup!=null&&!trayPopup.IsDisposed){trayPopup.Close();return;}var f=new TrayPopup(overlayEnabled,delegate(int action){if(action==0){overlayEnabled=!overlayEnabled;if(!overlayEnabled)Hide();else Tick();}else if(action==1)OpenOpacitySettings();else if(action==2)ConfirmReset();else if(action==3){quitting=true;Close();}});trayPopup=f;f.FormClosed+=(sender,e)=>{trayPopup=null;};f.Show();f.Activate();}
 class TrayPopup:Form {
 readonly bool shown; readonly Action<int> action; readonly float scale; int hover=-1,pressed=-1;
 static readonly Color Ink=Color.FromArgb(235,235,235);
 public TrayPopup(bool v,Action<int> a){shown=v;action=a;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;BackColor=Color.FromArgb(32,32,32);scale=GetScale(IntPtr.Zero);ClientSize=new Size((int)(260*scale),(int)(312*scale));var c=Cursor.Position;var w=Screen.FromPoint(c).WorkingArea;Location=new Point(Math.Max(w.Left,Math.Min(c.X-Width,w.Right-Width)),Math.Max(w.Top,Math.Min(c.Y-Height,w.Bottom-Height)));using(var p=Rounded(ClientRectangle,(int)(26*scale)))Region=new Region(p);KeyPreview=true;}
 Rectangle Item(int i){return new Rectangle(8,i==3?248:76+i*53,244,48);}
 int Hit(Point p){p=new Point((int)(p.X/scale),(int)(p.Y/scale));for(int i=0;i<4;i++)if(Item(i).Contains(p))return i;return -1;}
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
 using(var f=new Font("Malgun Gothic",15,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(Ink))g.DrawString("CEX",f,b,20,23);
 using(var f=new Font("Malgun Gothic",12,GraphicsUnit.Pixel))using(var b=new SolidBrush(Color.Silver))DrawRight(g,"v0.5.34",f,b,240,25);
 using(var p=new Pen(Color.FromArgb(65,65,65))){g.DrawLine(p,8,66,252,66);g.DrawLine(p,8,239,252,239);}
 string[] labels={shown?"오버레이 숨기기":"오버레이 표시","설정","기록 초기화","CEX 완전 종료"};
 for(int i=0;i<4;i++){var rect=Item(i);if(hover==i)using(var p=Rounded(rect,10))using(var b=new SolidBrush(Color.FromArgb(52,52,52)))g.FillPath(b,p);
 int y=rect.Y+24;using(var p=new Pen(i==2?Color.FromArgb(255,98,98):Ink,1.7f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;
 if(i==0){g.DrawEllipse(p,20,y-6,15,12);g.DrawEllipse(p,25,y-3,5,6);if(shown)g.DrawLine(p,19,y-9,36,y+9);}
 else if(i==1){g.DrawEllipse(p,20,y-8,16,16);g.DrawEllipse(p,25,y-3,6,6);for(int k=0;k<8;k++){double t=k*Math.PI/4;g.DrawLine(p,28+(float)Math.Cos(t)*8,y+(float)Math.Sin(t)*8,28+(float)Math.Cos(t)*10,y+(float)Math.Sin(t)*10);}}
 else if(i==2){g.DrawLine(p,20,y-6,36,y-6);g.DrawLine(p,25,y-9,31,y-9);g.DrawRectangle(p,23,y-6,10,14);g.DrawLine(p,27,y-2,27,y+4);g.DrawLine(p,30,y-2,30,y+4);}
 else {g.DrawArc(p,20,y-8,16,16,-55,290);g.DrawLine(p,28,y-10,28,y-1);}}
 using(var f=new Font("Malgun Gothic",16,GraphicsUnit.Pixel))using(var b=new SolidBrush(Ink))g.DrawString(labels[i],f,b,48,y-11);}
 }
 protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);hover=Hit(e.Location);Cursor=hover>=0?Cursors.Hand:Cursors.Default;Invalidate();}
 protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
 protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){pressed=Hit(e.Location);Capture=true;}}
 protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);int i=Hit(e.Location);bool run=e.Button==MouseButtons.Left&&i>=0&&i==pressed;pressed=-1;Capture=false;if(run)BeginInvoke(new Action(delegate{Close();action(i);}));}
 protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e);Close();}
 protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Escape)Close();}
 }
 static Bitmap TrashIcon(){var b=new Bitmap(24,24);using(var g=Graphics.FromImage(b))using(var p=new Pen(Color.FromArgb(235,75,75),2)){g.SmoothingMode=SmoothingMode.AntiAlias;p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawLine(p,4,6,20,6);g.DrawLine(p,9,3,15,3);g.DrawLine(p,6,6,7,20);g.DrawLine(p,18,6,17,20);g.DrawLine(p,7,20,17,20);g.DrawLine(p,10,10,10,16);g.DrawLine(p,14,10,14,16);}return b;}
 void ConfirmReset(){using(var f=new Form()){f.Text="기록 초기화";f.FormBorderStyle=FormBorderStyle.FixedDialog;f.StartPosition=FormStartPosition.CenterScreen;f.ShowInTaskbar=false;f.TopMost=true;f.MaximizeBox=false;f.MinimizeBox=false;f.BackColor=Color.FromArgb(32,32,32);f.ForeColor=Color.White;f.ClientSize=new Size(360,155);f.Font=new Font("Malgun Gothic",10);var label=new Label(){Text="기록을 초기화할까요?\r\n사냥 시간, 평균 전투 시간, 전투 횟수가 초기화됩니다.",Location=new Point(18,18),Size=new Size(324,76)};var cancel=new Button(){Text="취소",DialogResult=DialogResult.Cancel,Location=new Point(160,108),Size=new Size(85,32),FlatStyle=FlatStyle.Flat,ForeColor=Color.White};var reset=new Button(){Text="초기화",DialogResult=DialogResult.OK,Location=new Point(255,108),Size=new Size(85,32),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(165,45,45),ForeColor=Color.White};f.Controls.Add(label);f.Controls.Add(cancel);f.Controls.Add(reset);f.CancelButton=cancel;f.AcceptButton=cancel;if(f.ShowDialog()!=DialogResult.OK)return;}
 InterruptCount();huntTime.Reset();huntStarted=false;battles=0;measuredBattles=0;totalBattleSeconds=0;Invalidate();}
 int opacityPercent=100;
 Form opacitySettings;
 bool lightTheme;
 static string ThemePath(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CEX","theme.txt");}
 void LoadTheme(){try{lightTheme=File.ReadAllText(ThemePath()).Trim()=="white";}catch{}ApplyTheme();}
 void ApplyTheme(){BackColor=lightTheme?Color.FromArgb(248,247,243):Color.FromArgb(32,32,32);Invalidate();}
 void SetTheme(bool light){lightTheme=light;ApplyTheme();try{Directory.CreateDirectory(Path.GetDirectoryName(ThemePath()));File.WriteAllText(ThemePath(),light?"white":"black");}catch(Exception ex){Log(ex.Message);}}
 Color ForegroundInk(){return lightTheme?Color.FromArgb(35,38,42):Color.FromArgb(235,235,235);}

 int positionMode=0; Point freePosition=Point.Empty; bool freeSaved=false, moving=false; Point dragOffset;
 bool CanMove {get{return positionMode==2 && opacitySettings!=null && !opacitySettings.IsDisposed;}}
 static string PositionPath(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CEX","position.txt");}
 void LoadPosition(){try{var a=File.ReadAllText(PositionPath()).Split(',');positionMode=Math.Max(0,Math.Min(2,int.Parse(a[0])));freeSaved=bool.Parse(a[1]);freePosition=new Point(int.Parse(a[2]),int.Parse(a[3]));}catch{}}
 void SavePosition(){try{Directory.CreateDirectory(Path.GetDirectoryName(PositionPath()));File.WriteAllText(PositionPath(),positionMode+","+freeSaved+","+freePosition.X+","+freePosition.Y);}catch(Exception ex){Log(ex.Message);}}
 void SetPositionMode(int v){if(v==2&&positionMode!=2){freePosition=Location;freeSaved=true;}positionMode=v;moving=false;Capture=false;EnsureClickThrough();SavePosition();Tick();}
 protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(CanMove&&e.Button==MouseButtons.Left){moving=true;dragOffset=e.Location;Capture=true;}}
 protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(moving&&CanMove){freePosition=new Point(Cursor.Position.X-dragOffset.X,Cursor.Position.Y-dragOffset.Y);freeSaved=true;Location=freePosition;}}
 protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(moving){moving=false;Capture=false;SavePosition();}}

 static string OpacityPath(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CEX","opacity.txt");}
 void LoadOpacity(){try{int v;if(File.Exists(OpacityPath())&&int.TryParse(File.ReadAllText(OpacityPath()),out v))opacityPercent=Math.Max(20,Math.Min(100,v));}catch(Exception ex){Log(ex.Message);}ApplyOverlayOpacity();}
 void SetOpacityPercent(int v){opacityPercent=Math.Max(20,Math.Min(100,v));ApplyOverlayOpacity();try{string path=OpacityPath();Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,opacityPercent.ToString());}catch(Exception ex){Log(ex.Message);}}
 [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
 [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
 void ApplyOverlayOpacity(){Opacity=opacityPercent/100.0;if(IsHandleCreated)EnsureClickThrough();}
 void EnsureClickThrough(){int style=GetWindowLong(Handle,-20);SetWindowLong(Handle,-20,(style|0x00080000)&~0x00000020 | (CanMove?0:0x00000020));SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(opacityPercent*255.0/100.0),2);}
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);EnsureClickThrough();}
 void OpenOpacitySettings(){
 if(opacitySettings!=null&&!opacitySettings.IsDisposed){opacitySettings.Activate();return;}
 var f=new ModernSettings(opacityPercent,SetOpacityPercent,Icon,positionMode,SetPositionMode,lightTheme,SetTheme);opacitySettings=f;EnsureClickThrough();
 f.FormClosed+=(s,e)=>{opacitySettings=null;moving=false;Capture=false;EnsureClickThrough();SavePosition();};f.Show();
 }
 class ModernSettings:Form {
 bool light; Action<bool> setTheme; int mode; Action<int> setMode; int val; Action<int> apply; float scale; bool dragging, closePressed; Point mouse=new Point(-1,-1);
 static Color Bg=Color.FromArgb(25,27,31), Accent=Color.FromArgb(133,223,155), Muted=Color.FromArgb(158,163,173), Ink=Color.FromArgb(240,242,245);
 public ModernSettings(int v,Action<int> a,Icon icon,int m,Action<int> sm,bool l,Action<bool> st){light=l;setTheme=st;val=v;apply=a;mode=m;setMode=sm;Icon=icon;Text="CEX · 오버레이 설정";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;BackColor=Bg;scale=GetScale(IntPtr.Zero);var work=Screen.FromPoint(Cursor.Position).WorkingArea;ClientSize=new Size((int)(400*scale),(int)(620*scale));Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);using(var p=Rounded(ClientRectangle,(int)(24*scale)))Region=new Region(p);KeyPreview=true;}
 void Txt(Graphics g,string s,float size,Color c,float x,float y,bool bold=false){using(var f=new Font("Malgun Gothic",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush(c))g.DrawString(s,f,b,x,y);}
 void Fill(Graphics g,Rectangle r,int d,Color c){using(var p=Rounded(r,d))using(var b=new SolidBrush(c))g.FillPath(b,p);}
 void Line(Graphics g,int y){using(var p=new Pen(Color.FromArgb(53,56,62)))g.DrawLine(p,24,y,376,y);}
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
 Fill(g,new Rectangle(24,23,44,44),14,Color.FromArgb(48,59,53));using(var p=new Pen(Accent,2)){for(int i=0;i<3;i++){int y=35+i*10;g.DrawLine(p,35,y,57,y);g.DrawEllipse(p,39+(i%2)*9,y-3,6,6);}}
 Txt(g,"오버레이 설정",20,Ink,80,23,true);Txt(g,"CEX v0.5.34",12,Muted,81,49);Fill(g,new Rectangle(344,18,36,36),12,new Rectangle(344,18,36,36).Contains(mouse)?Color.FromArgb(83,48,53):Color.FromArgb(39,42,48));using(var p=new Pen(Ink,1.8f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawLine(p,356,30,368,42);g.DrawLine(p,368,30,356,42);}Line(g,82);
 Txt(g,"불투명도",16,Ink,24,100,true);Txt(g,"오버레이 표시 강도",12,Muted,24,124);using(var f=new Font("Malgun Gothic",32,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(Accent))DrawRight(g,val+"%",f,b,376,98);
 Fill(g,new Rectangle(32,163,336,6),6,Color.FromArgb(56,61,70));int x=32+(val-20)*336/80;if(x>32)Fill(g,new Rectangle(32,163,Math.Max(6,x-32),6),6,Accent);using(var b=new SolidBrush(Accent))g.FillEllipse(b,x-9,157,18,18);Txt(g,"투명",12,Muted,24,181);Txt(g,"불투명",12,Muted,334,181);
 int[] presets={40,60,80,100};for(int i=0;i<4;i++){int xx=24+i*90;bool selected=val==presets[i];Fill(g,new Rectangle(xx,211,82,38),12,selected?Color.FromArgb(52,75,60):Color.FromArgb(39,42,48));Txt(g,presets[i]+"%",15,selected?Accent:Ink,xx+22,220,true);}Line(g,266);Txt(g,"✓  변경 사항 자동 저장",12,Muted,24,280);Txt(g,"초기화",13,Ink,329,279);
 Line(g,310);Txt(g,"오버레이 위치",16,Ink,24,325,true);
 string[] names={"클라이언트 외부 상단 고정","거상 창 내부 상단 고정","고정 해제 · 자유 배치"};
 for(int i=0;i<3;i++){int y=355+i*40;Fill(g,new Rectangle(24,y,352,34),10,mode==i?Color.FromArgb(52,75,60):Color.FromArgb(39,42,48));Txt(g,mode==i?"●":"○",15,mode==i?Accent:Muted,35,y+6);Txt(g,names[i],14,Ink,58,y+6);}
 Txt(g,"자유 배치: 설정창을 열었을 때만 드래그 가능",12,Muted,24,481);Txt(g,"해상도 자동 감지 · 전체화면 중앙 상단",12,Muted,24,501);
 Line(g,530);Txt(g,"오버레이 테마",16,Ink,24,540,true);
 for(int i=0;i<2;i++){int themeX=24+i*180;bool selected=light==(i==1);Fill(g,new Rectangle(themeX,570,172,34),10,selected?Color.FromArgb(52,75,60):Color.FromArgb(39,42,48));Fill(g,new Rectangle(themeX+12,578,18,18),5,i==1?Color.FromArgb(248,247,243):Color.FromArgb(15,15,15));Txt(g,i==1?"화이트 테마":"블랙 테마",14,selected?Accent:Ink,themeX+38,577);}

 }
 void Set(int v){v=Math.Max(20,Math.Min(100,((v+2)/5)*5));if(v!=val){val=v;apply(v);Invalidate();}}
 Point Logical(Point p){return new Point((int)(p.X/scale),(int)(p.Y/scale));}
 void Slide(int x){Set(20+(int)Math.Round((x-32)*80.0/336));}
 protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;Point p=Logical(e.Location);if(new Rectangle(344,14,40,45).Contains(p)){closePressed=true;Capture=true;return;}for(int i=0;i<2;i++)if(new Rectangle(24+i*180,570,172,34).Contains(p)){light=i==1;setTheme(light);Invalidate();return;}for(int i=0;i<3;i++)if(new Rectangle(24,355+i*40,352,34).Contains(p)){mode=i;setMode(i);Invalidate();return;}if(p.Y>=148&&p.Y<=180){dragging=true;Capture=true;Slide(p.X);return;}for(int i=0;i<4;i++)if(new Rectangle(24+i*90,211,82,38).Contains(p)){Set(40+i*20);return;}if(new Rectangle(315,270,70,38).Contains(p))Set(100);}
 protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);mouse=Logical(e.Location);if(dragging)Slide(mouse.X);Invalidate();Cursor=(mouse.Y>=148&&mouse.Y<=180||mouse.Y>=211&&mouse.Y<=249||mouse.X>=315&&mouse.Y>=270||mouse.X>=344&&mouse.Y<=59||mouse.Y>=355&&mouse.Y<=469||mouse.Y>=570&&mouse.Y<=604)?Cursors.Hand:Cursors.Default;}
 protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);bool close=closePressed&&e.Button==MouseButtons.Left&&new Rectangle(344,14,40,45).Contains(Logical(e.Location));closePressed=false;dragging=false;Capture=false;if(close)BeginInvoke(new Action(Close));}
 protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Escape)Close();else if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)Set(val-5);else if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)Set(val+5);}
 }
 float uiScale=1f;
 static void EnableDpiAwareness(){try{if(SetProcessDpiAwarenessContext(new IntPtr(-4)))return;}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}SetProcessDPIAware();}
 static float GetScale(IntPtr h){try{if(h!=IntPtr.Zero){uint dpi=GetDpiForWindow(h); // use monitor DPI even for DPI-unaware game windows
 IntPtr monitor=MonitorFromWindow(h,2);uint x,y;if(GetDpiForMonitor(monitor,0,out x,out y)==0 && x>0)return x/96f;if(dpi>0)return dpi/96f;}}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}using(Graphics g=Graphics.FromHwnd(IntPtr.Zero))return g.DpiX/96f;}
 void ResizeOverlay(int width,float scale){uiScale=Math.Max(1f,Math.Min(4f,scale));int height=(int)Math.Ceiling(108*uiScale);if(Width!=width||Height!=height||Region==null){ClientSize=new Size(width,height);using(var shape=Rounded(new Rectangle(0,0,Width,Height),(int)Math.Round(16*uiScale))){var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();}}}
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
 [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h,int type,out uint x,out uint y);
 static GraphicsPath Rounded(Rectangle r,int d){var p=new GraphicsPath();p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
 Color Tone(){if(lightTheme)return ratio<=.2?Color.FromArgb(190,40,40):ratio<=.5?Color.FromArgb(145,95,0):Color.FromArgb(25,125,65);return ratio<=.2?Color.FromArgb(255,98,98):ratio<=.5?Color.FromArgb(244,191,98):Color.FromArgb(133,223,155);}
 static void DrawRight(Graphics g,string text,Font f,Brush b,int right,int y){using(var fmt=new StringFormat()){fmt.Alignment=StringAlignment.Far;g.DrawString(text,f,b,new PointF(right,y),fmt);}}
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(uiScale,uiScale);int logicalWidth=(int)Math.Floor(ClientSize.Width/uiScale);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
 Color tone=hasValue?Tone():(lightTheme?Color.FromArgb(100,104,110):Color.FromArgb(180,184,190));
 using(var f=new Font("Malgun Gothic",13.333f,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(ForegroundInk()))g.DrawString("CEX v0.5.34",f,b,14,10);
 using(var f=new Font("Malgun Gothic",21.333f,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(tone))g.DrawString(hasValue?string.Format("약 {0:N0} / 4,000 ({1:P1})",Math.Round(ratio*4000),ratio):"포만감 인식 대기",f,b,13,38);
 using(var f=new Font("Malgun Gothic",12f,FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush((lightTheme?Color.FromArgb(90,94,100):Color.FromArgb(170,170,170)))){DrawRight(g,"사냥 시간",f,b,logicalWidth-274,20);DrawRight(g,"평균 전투 시간",f,b,logicalWidth-132,20);DrawRight(g,"전투 횟수",f,b,logicalWidth-16,20);}
 using(var f=new Font("Malgun Gothic",21.333f,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(!huntStarted?Color.FromArgb(136,136,136):huntTime.IsRunning?ForegroundInk():(lightTheme?Color.FromArgb(145,95,0):Color.FromArgb(229,195,107))))DrawRight(g,HuntText(),f,b,logicalWidth-274,39);
 using(var f=new Font("Malgun Gothic",21.333f,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(ForegroundInk()))DrawRight(g,string.Format("{0:N0}회",battles),f,b,logicalWidth-16,39);
 using(var f=new Font("Malgun Gothic",21.333f,FontStyle.Bold,GraphicsUnit.Pixel))using(var b=new SolidBrush(measuredBattles==0?Color.Gray:ForegroundInk()))DrawRight(g,AverageText(),f,b,logicalWidth-132,39);
 var rect=new Rectangle(16,82,logicalWidth-32,13);using(var p=Rounded(rect,8))using(var b=new SolidBrush((lightTheme?Color.FromArgb(220,222,224):Color.FromArgb(53,57,66)))){g.FillPath(b,p);if(hasValue&&ratio>0){g.SetClip(p);using(var fill=new SolidBrush(tone))using(var fp=Rounded(new Rectangle(16,82,Math.Max(8,(int)((logicalWidth-32)*ratio)),13),8))g.FillPath(fill,fp);g.ResetClip();}}
 }
 protected override void OnFormClosing(FormClosingEventArgs e){if(!quitting && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;ShowInTaskbar=false;return;}base.OnFormClosing(e);}
 protected override void OnFormClosed(FormClosedEventArgs e){timer.Stop();if(opacitySettings!=null)opacitySettings.Close();tray.Visible=false;tray.Dispose();base.OnFormClosed(e);}
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.ExStyle=(cp.ExStyle | 0x00000080 | 0x08000000 | 0x00080000 | 0x00000020) & ~0x00040000; return cp; } }
 protected override void WndProc(ref Message m){if(m.Msg==0x02E0){Invalidate();return;}if(m.Msg==0x0084){m.Result=new IntPtr(CanMove?1:-1);return;}if(m.Msg==0x0021){m.Result=new IntPtr(3);return;}base.WndProc(ref m);}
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
 void Hold(){Invalidate();}
 static bool Green(Color c){return c.G>65 && c.G>c.R*1.20 && c.G>c.B*1.8;}
 static bool Gray(Color c){return c.R>=35 && c.R<=110 && Math.Abs(c.R-c.G)<=15 && Math.Abs(c.G-c.B)<=18;}
 static bool Dark(Color c){return c.R<25&&c.G<25&&c.B<25;}
 string lastStatus=""; void Status(string value){if(value!=lastStatus){lastStatus=value;if(value.StartsWith("Capture error:",StringComparison.Ordinal))Log(value);}}
 long nextSearch=0; Stopwatch uptime=Stopwatch.StartNew();
 IntPtr FindGame(){if(trackedGame!=IntPtr.Zero && IsWindow(trackedGame))return trackedGame; if(uptime.ElapsedMilliseconds<nextSearch)return IntPtr.Zero;nextSearch=uptime.ElapsedMilliseconds+500;foreach(Process p in Process.GetProcesses()){using(p){try{if(p.MainWindowTitle.Trim().Equals("Gersang",StringComparison.OrdinalIgnoreCase))return p.MainWindowHandle;}catch{}}}return IntPtr.Zero;}
 void Tick(){try{
 UpdateHunt();
 if(!overlayEnabled)Hide();
 IntPtr h=FindGame(); if(h!=trackedGame){InterruptCount();trackedGame=h;hasValue=false;ratio=0;} RECT r; PT pt=new PT();
 if(h==IntPtr.Zero||IsIconic(h)||!IsWindowVisible(h)||!GetClientRect(h,out r)||!ClientToScreen(h,ref pt)||r.R<=0||r.B<=0){Status("Game unavailable or minimized");Hide();if(h==IntPtr.Zero)InterruptCount();else CaptureUnavailable();Hold();return;}
 Status("Client size: "+r.R+"x"+r.B);
 RECT outer; if(!GetWindowRect(h,out outer)){Hide();CaptureUnavailable();return;}
 var screen=Screen.FromHandle(h);var work=screen.WorkingArea;var display=screen.Bounds;
 bool full=pt.X<=display.Left+2&&pt.Y<=display.Top+2&&pt.X+r.R>=display.Right-2&&pt.Y+r.B>=display.Bottom-2;
 bool inside=full||positionMode==1;
 var area=full?display:work;
 int inset=inside?(int)Math.Ceiling(180*r.R/1024.0):0;
 int newWidth=Math.Min(area.Width,Math.Max(400,r.R-2*inset)); ResizeOverlay(newWidth,Math.Min(GetScale(h),newWidth/650f));
 Point target=new Point(Math.Max(area.Left,Math.Min(pt.X+(r.R-Width)/2,area.Right-Width)),inside?Math.Max(area.Top,pt.Y):Math.Max(area.Top,outer.T-Height));
 if(positionMode==2){if(!freeSaved){freePosition=target;freeSaved=true;}var a=Screen.FromPoint(freePosition).WorkingArea;target=new Point(Math.Max(a.Left,Math.Min(freePosition.X,a.Right-Width)),Math.Max(a.Top,Math.Min(freePosition.Y,a.Bottom-Height)));}
 if(!moving&&Location!=target)Location=target;
 if(overlayEnabled&&!Visible)Show();

 double sx=r.R/1024.0,sy=r.B/768.0;
 region=new Rectangle(pt.X+(int)Math.Round(86*sx),pt.Y+(int)Math.Round(666*sy),Math.Max(1,(int)Math.Round(152*sx)),Math.Max(1,(int)Math.Round(14*sy)));
 if(Visible&&Bounds.IntersectsWith(region)){CaptureUnavailable();Hold();return;}
 foreach(int x in new int[]{0,region.Width/2,region.Width-1}){PT q=new PT(){X=region.X+x,Y=region.Y+region.Height/2};if(GetAncestor(WindowFromPoint(q),2)!=h){CaptureUnavailable();Hold();return;}}
 using(Bitmap raw=new Bitmap(region.Width,region.Height))using(Bitmap b=new Bitmap(152,14)){using(Graphics g=Graphics.FromImage(raw))g.CopyFromScreen(region.Location,Point.Empty,region.Size);using(Graphics g=Graphics.FromImage(b)){g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(raw,new Rectangle(0,0,152,14));}
 // 147 interior pixels; allow small offsets for the client UI.
 int bestScore=-1,bestFill=0;
 for(int x=0;x<=4;x++)for(int y=0;y<=4;y++){
 int border=0;for(int i=0;i<147;i++)if(Dark(b.GetPixel(x+i,y))&&Dark(b.GetPixel(x+i,y+9)))border++;
 if(border<140)continue;
 int[] fills=new int[6];int score=0;bool ok=true;
 for(int j=0;j<6;j++){int green=0,good=0;bool empty=false;for(int i=0;i<147;i++){Color c=b.GetPixel(x+i,y+2+j);if(Green(c)&&!empty){green++;good++;}else if(Gray(c)){empty=true;good++;}else{empty=true;}}if(good<143){ok=false;break;}fills[j]=green;score+=good;}
 if(!ok)continue;Array.Sort(fills);if(fills[5]-fills[0]>3)continue;
 score+=border;if(score>bestScore){bestScore=score;bestFill=fills[3];}}
 if(bestScore<0){ObserveBattleClock(BattleClockVisible(h,pt,sx,sy),false,ResultVisible(h,pt,sx,sy));ObserveGauge(false);Hold();return;}ObserveBattleClock(false,true,false);ObserveGauge(true);ratio=bestFill/147.0;hasValue=true;}
 Invalidate();
 }catch(Exception ex){Status("Capture error: "+ex.Message);if(trackedGame==IntPtr.Zero||!IsWindow(trackedGame)){Hide();InterruptCount();}else CaptureUnavailable();Hold();}}
}

internal static class CexUpdate {
 const string Root="https://github.com/psw2972-create/CEX/releases/download/v";
 const string Manifest="https://raw.githubusercontent.com/psw2972-create/CEX/main/update-exe.json";
 static void Log(Exception e){try{string d=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CEX","Logs");Directory.CreateDirectory(d);File.AppendAllText(Path.Combine(d,"update.log"),DateTime.Now+" "+e+Environment.NewLine);}catch{}}
 static string Hash(string p){using(var h=System.Security.Cryptography.SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
 static string Q(string s){return "\""+s+"\"";}
 static bool Valid(string v){return System.Text.RegularExpressions.Regex.IsMatch(v,@"^\d+\.\d+\.\d+$");}
 public static bool Check(){string tmp=null;try{
 if(Environment.GetCommandLineArgs().Length>1)return false;
 System.Net.ServicePointManager.SecurityProtocol=(System.Net.SecurityProtocolType)3072;
 using(var w=new Client()){string j=w.DownloadString(Manifest);var m=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(j);string v=m["version"],hash=m["sha256"];
 if(!Valid(v)||new Version(v)<=new Version("0.5.34"))return false;
 if(!System.Text.RegularExpressions.Regex.IsMatch(hash,"^[a-fA-F0-9]{64}$"))throw new IOException("Invalid hash");
 string exe=Application.ExecutablePath;tmp=Path.Combine(Path.GetDirectoryName(exe),"CEX-update-"+Guid.NewGuid().ToString("N")+".exe");w.DownloadFile(Root+v+"/CEX.exe",tmp);
 if(!Hash(tmp).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new IOException("Update hash mismatch");
 Process.Start(new ProcessStartInfo(tmp,"--apply "+Q(exe)+" "+Process.GetCurrentProcess().Id+" "+hash){UseShellExecute=false});return true;}
 }catch(Exception e){Log(e);if(tmp!=null)try{File.Delete(tmp);}catch{}return false;}}
 public static void Cleanup(string[] a){if(a.Length!=2||a[0]!="--updated")return;try{string p=a[1];if(Path.GetDirectoryName(p)!=Path.GetDirectoryName(Application.ExecutablePath)||!Path.GetFileName(p).StartsWith("CEX-update-",StringComparison.Ordinal))return;for(int i=0;i<20;i++){try{File.Delete(p);break;}catch(IOException){System.Threading.Thread.Sleep(100);}} File.Delete(Application.ExecutablePath+".bak");}catch(Exception e){Log(e);}}
 public static bool Apply(string[] a){if(a.Length!=4||a[0]!="--apply")return false;string target=a[1],self=Application.ExecutablePath,backup=target+".bak";bool replaced=false;try{
 if(!Hash(self).Equals(a[3],StringComparison.OrdinalIgnoreCase))throw new IOException("Hash mismatch");
 if(!String.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(self),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(self).StartsWith("CEX-update-",StringComparison.Ordinal))throw new IOException("Invalid update path");
 try{using(var p=Process.GetProcessById(int.Parse(a[2])))if(!p.WaitForExit(15000))throw new IOException("Previous process still running");}catch(ArgumentException){}
 string staged=self+".stage";File.Copy(self,staged,true);File.Replace(staged,target,backup);replaced=true;
 Process.Start(new ProcessStartInfo(target,"--updated "+Q(self)){UseShellExecute=false});
 }catch(Exception e){Log(e);try{if(replaced)File.Replace(backup,target,null);Process.Start(new ProcessStartInfo(target,"--skip-update"){UseShellExecute=false});}catch(Exception x){Log(x);}}return true;}
 class Client:System.Net.WebClient{protected override System.Net.WebRequest GetWebRequest(Uri u){var r=base.GetWebRequest(u);r.Timeout=8000;var h=r as System.Net.HttpWebRequest;if(h!=null)h.ReadWriteTimeout=8000;return r;}}
}
