using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.Serialization;

internal static class BattleTests {
    public static void Main() { CEX.TestBattleHud(); }
}

// Compile only with this suite. No WinForms window or live game is needed.
public partial class CEX {
    static int checks;
    static void CheckBattle(bool ok, string name) {
        if (!ok) throw new Exception(name);
        checks++;
    }
    static void PaintSamples(Bitmap target, int[,] samples) {
        for (int i=0; i<samples.GetLength(0); ++i)
            target.SetPixel(samples[i,0], samples[i,1],
                Color.FromArgb(samples[i,2], samples[i,3], samples[i,4]));
    }
    void ReturnToField() {
        ObserveBattleClock(false,true,false);
        ObserveGauge(true);
    }
    internal static void TestBattleHud() {
        CheckBattle(!CheckFixedHud(1,1), "avoid duplicate base capture");
        CheckBattle(!CheckFixedHud(.8,.8), "stay within small client");
        using (var clock=new Bitmap(180,70))
        using (var result=new Bitmap(270,110)) {
            CheckBattle(!MatchesClock(clock) && !MatchesResult(result), "empty capture");
            PaintSamples(clock,BattleSamples);
            PaintSamples(result,ResultSamples);
            CheckBattle(MatchesClock(clock) && MatchesResult(result), "fixed HUD pixels");
        }

        // Initialize only the timing state, bypassing the UI and worker startup.
        var o=(CEX)FormatterServices.GetUninitializedObject(typeof(CEX));
        GC.SuppressFinalize(o);
        o.uptime=Stopwatch.StartNew();
        o.huntTime=new Stopwatch();
        o.missingTime=new Stopwatch();
        foreach (int width in new[]{1280,1440}) {
            CheckBattle(CheckFixedHud(width/1024.0,width*3/4/768.0), "fixed HUD "+width);
            foreach (bool logical in new[]{false,true}) {
                o.logicalBaseClient=logical;
                o.InterruptCount();
                o.ReturnToField();
                int count=o.battles, measured=o.measuredBattles;
                for(int i=0;i<15;i++) o.ObserveCombatFrame(false,false);
                o.ReturnToField();
                CheckBattle(o.battles==count && !o.huntTime.IsRunning, "unknown screen");
                for(int i=0;i<3;i++) o.ObserveCombatFrame(true,false);
                CheckBattle(o.huntTime.IsRunning && o.pendingBattle, "confirmed battle");
                for(int i=0;i<5;i++) o.ObserveCombatFrame(true,true);
                o.ReturnToField();
                o.ReturnToField();
                CheckBattle(o.battles==count+1 && o.measuredBattles==measured+1, "single result");
                for(int i=0;i<3;i++) o.ObserveCombatFrame(true,false);
                o.ReturnToField();
                CheckBattle(o.battles==count+2 && o.measuredBattles==measured+1, "missed result");
                for(int i=0;i<3;i++) o.ObserveCombatFrame(true,false);
                o.InterruptCount();
                o.ReturnToField();
                CheckBattle(o.battles==count+2, "switch client");
            }
        }
        string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString());
        System.IO.Directory.CreateDirectory(folder);
        try {
            o.dropFolder=folder;
            string signal=System.IO.Path.Combine(folder,"pause.txt");
            o.InterruptCount();
            o.ReturnToField();
            o.BeginHunt();
            int before=o.battles;
            o.ToggleMeasurement();
            CheckBattle(o.paused && !o.huntTime.IsRunning && System.IO.File.ReadAllText(signal)=="1","pause both");
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(false,false);
            CheckBattle(!o.huntTime.IsRunning,"one hit insufficient");
            o.ObserveCombatFrame(true,false);
            CheckBattle(!o.paused && o.pendingBattle && o.huntTime.IsRunning && System.IO.File.ReadAllText(signal)=="0","manual restart with missed frame");
            o.ToggleMeasurement();
            for(int i=0;i<10;i++)o.ObserveCombatFrame(true,false);
            CheckBattle(o.pauseWaitForEnd && !o.huntTime.IsRunning,"same battle blocked");
            o.clockObscured=true;
            for(int i=0;i<=20;i++)o.ResumeOnClock(false,false,i*100);
            o.clockObscured=false;
            o.ResumeOnClock(false,false,3000);
            o.ResumeOnClock(false,false,5000);
            CheckBattle(o.pauseWaitForEnd,"occlusion and stall cannot rearm");
            for(int i=1;i<=15;i++)o.ResumeOnClock(false,false,5000+i*100);
            CheckBattle(!o.pauseWaitForEnd && !o.huntTime.IsRunning,"gap alone never starts");
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(true,false);
            CheckBattle(o.huntTime.IsRunning && o.pendingBattle,"restart after missing result and field");
            o.ObserveCombatFrame(false,true);
            o.ReturnToField();
            CheckBattle(o.battles==before+1,"one new battle only");
            o.PauseHunt();
            CheckBattle(!o.paused && System.IO.File.ReadAllText(signal)=="1","idle stops drops");
            o.ResumeOnClock(true,false,100);
            o.ResumeOnClock(true,false,1000);
            CheckBattle(!o.huntTime.IsRunning,"expired clock hit");
            o.ReturnToField();
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(false,true);
            CheckBattle(o.battles==before+1 && !o.huntTime.IsRunning,"no count while stopped");
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(false,false);
            o.ObserveCombatFrame(true,false);
            CheckBattle(o.huntTime.IsRunning && System.IO.File.ReadAllText(signal)=="0","automatic restart with missed frame");
            o.ToggleMeasurement();
            o.ObserveCombatFrame(false,true);
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(true,false);
            CheckBattle(o.huntTime.IsRunning,"result rearms");
            o.ToggleMeasurement();
            o.ReturnToField();
            o.ObserveCombatFrame(true,false);
            o.ObserveCombatFrame(true,false);
            CheckBattle(o.huntTime.IsRunning,"field rearms");
            o.ObserveCombatFrame(false,true);
            o.ToggleMeasurement();
            CheckBattle(!o.pauseWaitForEnd,"pause on result");
        } finally {System.IO.Directory.Delete(folder,true);}
        Console.WriteLine("Battle checks passed: "+checks);
    }
}
