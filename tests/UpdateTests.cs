using System;
internal static class UpdateTests {
 static int checks;
 static void Expect(string value,bool force,bool install) {
  if(CexUpdate.ShouldInstall(value,force)!=install)throw new Exception("Version decision: "+value);
  checks++;
 }
 public static void Main(){
  Version v=CexUpdate.CurrentVersion;
  Expect(v.ToString(),false,false);
  Expect(v.ToString(),true,false);
  Expect(new Version(v.Major,v.Minor,v.Build+1).ToString(),false,true);
  Expect("0.6.39",false,false);
  Expect("0.6.39",true,true);
  Expect("0.6.30",true,true);
  Expect("0.6.29",true,false);
  Expect("0.7.0-test",true,false);
  Expect(null,true,false);
  Expect("0.7",false,false);
  Expect("9999999999999.0.0",false,false);
  Console.WriteLine("Update checks passed: "+checks);
 }
}
