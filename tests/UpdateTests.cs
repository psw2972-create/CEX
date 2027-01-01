using System.IO;
using System;
internal static class UpdateTests {
 static int checks;
 static void Expect(string value,bool force,bool install) {
  if(CexUpdate.ShouldInstall(value,force)!=install)throw new Exception("Version decision: "+value);
  checks++;
 }
 static void Check(bool ok,string reason){
  if(!ok)throw new Exception(reason);
  checks++;
 }
 static void TestReplacementCleanup(){
  const string name="CUCKOO.exe~RF51ed2cb0.TMP";
  Check(CexUpdate.IsReplacementName(name),"reported filename");
  foreach(string bad in new[]{"CUCKOO.exe","CUCKOO.exe~RF12345678.TMP.bak","CUCKOO.exe~RF1234567x.TMP","CUCKOO.exe~RF123.TMP","hunt-history.json.tmp","update-session.json.tmp","Other.exe~RF51ed2cb0.TMP"})
   Check(!CexUpdate.IsReplacementName(bad),bad);
  if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return;
  string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  try{
   string exe=Path.Combine(root,"CUCKOO.exe"),candidate=Path.Combine(root,name);
   File.WriteAllText(exe,"new");
   File.WriteAllText(candidate,"old");
   var allowed=new System.Collections.Generic.HashSet<string>();
   using(var hash=System.Security.Cryptography.SHA256.Create())
    allowed.Add(BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(candidate))).Replace("-","").ToLowerInvariant());
   Directory.CreateDirectory(Path.Combine(root,"nested"));
   string[] keep={"CUCKOO.exe~RF00000000.TMP","CUCKOO.exe~RFabcdef12.TMP","hunt-history.json.tmp","update-session.json.tmp","Other.exe~RF12345678.TMP",Path.Combine("nested",name)};
   foreach(string f in keep)File.WriteAllText(Path.Combine(root,f),"old");
   File.WriteAllText(Path.Combine(root,keep[0]),"bad");
   string readOnly=Path.Combine(root,keep[1]);
   File.SetAttributes(readOnly,FileAttributes.ReadOnly);
   try{
    using(var held=File.Open(candidate,FileMode.Open,FileAccess.Read,FileShare.None))
     Check(CexUpdate.CleanReplacements(exe,allowed)==0,"locked file");
    Check(CexUpdate.CleanReplacements(exe,allowed)==1&&!File.Exists(candidate),"retry verified file");
    Check(CexUpdate.CleanReplacements(exe,allowed)==0,"idempotence");
    Check(File.ReadAllText(exe)=="new","installed exe unchanged");
    foreach(string f in keep)Check(File.Exists(Path.Combine(root,f)),f);
   }finally{if(File.Exists(readOnly))File.SetAttributes(readOnly,FileAttributes.Normal);}
  }finally{Directory.Delete(root,true);}
 }
 public static void Main(){
  TestReplacementCleanup();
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
