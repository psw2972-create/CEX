using System;
using System.IO;

// Compile with CEX.cs and /main:BaekchilReminderTests using the app's framework references.
internal static class BaekchilReminderTests {
 static int checks;
 static void Check(bool pass, string name) {
  if (!pass) throw new Exception(name);
  checks++;
 }
 public static void Main() {
  string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
  try {
   DateTime friday = new DateTime(2026,12,18);
   int count = 0;
   Action<string> send = text => { if (text != "백칠퀘") throw new Exception(text); count++; };
   Action<DateTime> launch = time => new BaekchilReminder(root).Poll(time, send);
   var settings = new BaekchilReminder(root);
   Check(settings.Enabled, "default on");
   launch(friday.AddTicks(-1));
   Check(count == 0, "Thursday");
   launch(friday);
   Check(count == 1, "Friday midnight");
   launch(friday.AddDays(1).AddTicks(-1));
   Check(count == 1, "Friday restart");
   settings.Enabled = false;
   Check(!new BaekchilReminder(root).Enabled, "persist off");
   settings.Enabled = true;
   launch(friday.AddHours(23));
   Check(count == 1, "toggle cannot reset day");
   launch(friday.AddDays(2).AddTicks(-1));
   Check(count == 1, "Saturday");
   launch(friday.AddDays(2));
   launch(friday.AddDays(3).AddTicks(-1));
   Check(count == 2, "Sunday once");
   for(int d=3;d<=6;d++) launch(friday.AddDays(d));
   Check(count == 2, "Monday to Thursday");
   launch(friday.AddDays(8));
   Check(count == 2, "missed Friday never on Saturday");
   launch(friday.AddDays(10).AddTicks(-1));
   Check(count == 3, "next Sunday last tick");
   settings.Enabled = false;
   launch(friday.AddDays(14));
   launch(friday.AddDays(16));
   Check(count == 3, "both days off");
   settings.Enabled = true;
   Check(new BaekchilReminder(root).Enabled, "persist on");
   launch(friday.AddDays(17));
   Check(count == 3, "no Monday catch-up");
   DateTime next = friday.AddDays(21);
   try { settings.Poll(next, text => {throw new IOException();}); }
   catch(IOException) {}
   launch(next.AddHours(12));
   Check(count == 4, "retry failed dispatch");
   var live = new BaekchilReminder(Path.Combine(root, "live"));
   count = 0;
   live.Poll(friday.AddTicks(-1), send);
   Check(count == 0, "running Thursday");
   Check(live.Poll(friday, send) && count == 1, "running across Friday midnight");
   Check(!live.Poll(friday.AddMilliseconds(100), send) && count == 1, "skip repeated tick");
   DateTime sunday = friday.AddDays(2);
   live.Poll(sunday.AddTicks(-1), send);
   live.Poll(sunday, send);
   Check(count == 2, "running across Sunday midnight");
   live.Poll(sunday.AddHours(1), send);
   new BaekchilReminder(Path.Combine(root, "live")).Poll(sunday.AddHours(2), send);
   Check(count == 2, "no duplicate on update restart");
   live.Poll(friday.AddDays(7).AddHours(8), send);
   Check(count == 3, "wake on Friday");
   live.Poll(sunday.AddDays(8), send);
   Check(count == 3, "wake Monday skips missed Sunday");
   live.Enabled = false;
   live.Poll(friday.AddDays(14), send);
   Check(count == 3, "disabled across midnight");
   live.Enabled = true;
   try { live.Poll(sunday.AddDays(14), text => {throw new IOException();}); }
   catch(IOException) {}
   live.Poll(sunday.AddDays(14).AddMinutes(1), send);
   Check(count == 4, "running retries failed dispatch");
   Console.WriteLine("PASS: "+checks);
  } finally {
   if (Directory.Exists(root)) Directory.Delete(root, true);
  }
 }
}
