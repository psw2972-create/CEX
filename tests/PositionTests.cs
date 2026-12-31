using System;
using System.Drawing;
internal static class PositionTests {
 [STAThread] public static void Main(){CEX.TestPositions();}
}
public partial class CEX {
 static int positionChecks;
 static void VerifyPosition(Point p,int x,int y){
  if(p.X!=x||p.Y!=y)throw new Exception("Unexpected position "+p+" expected "+x+","+y);
  positionChecks++;
 }
 internal static void TestPositions(){
  var area=new Rectangle(0,0,1920,1040);
  var window=new RECT{L=-7,T=247,R=1033,B=1047};
  var centered=new RECT{L=300,T=100,R=1340,B=900};
  // Current window aligned left and bottom, including old clamped saves.
  VerifyPosition(RestoreOrigin(new SavedRect{X=-7,Y=247},window,area),-7,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=0,Y=240},window,area),-7,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=1,Y=239},window,area),-7,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=887,Y=247},window,area),887,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-1200,Y=4000},centered,area),0,240);
  VerifyPosition(RestoreOrigin(new SavedRect{X=300,Y=150},window,area),300,150);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-1927,Y=247},window,new Rectangle(-1920,0,1920,1040)),-1927,247);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-14,Y=254},centered,area),-14,254);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-7,Y=-7},window,area),-7,-7);
  VerifyPosition(RestoreOrigin(new SavedRect{X=600,Y=500},centered,new Rectangle(0,0,900,700)),0,0);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-20,Y=260},centered,area),-20,260);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-21,Y=261},centered,area),0,240);
  VerifyPosition(RestoreOrigin(new SavedRect{X=900,Y=-20},centered,area),900,-20);
  VerifyPosition(RestoreOrigin(new SavedRect{X=901,Y=-21},centered,area),880,0);
  VerifyPosition(RestoreOrigin(new SavedRect{X=320,Y=80},centered,area),300,100);
  VerifyPosition(RestoreOrigin(new SavedRect{X=321,Y=79},centered,area),321,79);
  VerifyPosition(RestoreOrigin(new SavedRect{X=301,Y=150},centered,area),300,150);
  VerifyPosition(RestoreOrigin(new SavedRect{X=-20,Y=260},new RECT{L=-21,T=261,R=1019,B=1061},area),-20,260);
  VerifyPosition(RestoreOrigin(new SavedRect{X=40,Y=247},window,new Rectangle(40,0,1880,1040)),40,247);
  for(int n=0;n<=20;n++){
   var edge=new RECT{L=-n,T=240+n,R=1040-n,B=1040+n};
   VerifyPosition(RestoreOrigin(new SavedRect{X=0,Y=240},edge,area),-n,240+n);
   VerifyPosition(RestoreOrigin(new SavedRect{X=-n,Y=240+n},centered,area),-n,240+n);
  }
  Console.WriteLine("Window positioning checks passed: "+positionChecks);
 }
}
