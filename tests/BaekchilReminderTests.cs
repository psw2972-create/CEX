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
   Action<DateTime> launch = time => new BaekchilReminder(root).OnStartup(time, send);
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
   try { settings.OnStartup(next, text => {throw new IOException();}); }
   catch(IOException) {}
   launch(next.AddHours(12));
   Check(count == 4, "retry failed dispatch");
   Console.WriteLine("PASS: "+checks);
  } finally {
   if (Directory.Exists(root)) Directory.Delete(root, true);
  }
 }
}
