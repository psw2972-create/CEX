using System;
using System.Drawing;
internal static class PositionTests {
 [STAThread] public static void Main(){CEX.TestPositions();}
}
public partial class CEX {
 static void VerifyPosition(Point p,int x,int y){
  if(p.X!=x||p.Y!=y)throw new Exception("Unexpected position "+p+" expected "+x+","+y);
 }
 internal static void TestPositions(){
  var area=new Rectangle(0,0,1920,1040);
  var window=new RECT{L=-7,T=247,R=1033,B=1047};
  var frame=new RECT{L=0,T=247,R=1026,B=1040};
  VerifyPosition(RestoreOrigin(new SavedRect{X=-7,Y=247},window,area,frame,12),-7,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=0,Y=240},window,area,frame,12),-7,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=887,Y=247},window,area,frame,12),887,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-1200,Y=4000},window,area,frame,12),0,240);
  VerifyPosition(RestoreOrigin(new SavedRect{X=300,Y=150},window,area,frame,12),300,150);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-7,Y=247},window,area,window,12),0,240);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-1927,Y=247},window,new Rectangle(-1920,0,1920,1040),frame,12),-1927,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-14,Y=254},window,area,new RECT{L=7,T=247,R=1019,B=1033},24),-14,254);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-7,Y=-7},window,area,frame,12),-7,0);
  VerifyPosition(RestoreOrigin(new SavedRect{X=600,Y=500},window,new Rectangle(0,0,900,700),frame,12),0,0);
  Console.WriteLine("Window positioning checks passed: 10");
 }
}
