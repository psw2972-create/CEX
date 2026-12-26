using System;
using Microsoft.Win32;
internal static class LoginTests {
 public static void Main(){CEX.CheckLogin();}
}
public partial class CEX {
 internal static void CheckLogin(){
  if(ElevationArguments(new string[0])!="--interactive")throw new Exception("manual UAC");
  if(ElevationArguments(new[]{"--startup"})!="--startup --elevated")throw new Exception("login UAC");
  string[] child={"--startup","--elevated"};
  if(IsLoginLaunch(child)||ElevationArguments(child)!=null)throw new Exception("no repeat delay or UAC");
  foreach(string arg in new[]{"--updated","--skip-update","--apply","--interactive"})
   if(ElevationArguments(new[]{arg})!=null)throw new Exception("unexpected elevation "+arg);
  string path=@"C:\쿠쿠 테스트\CUCKOO.exe";
  if(OwnLogin(null)||OwnLogin("other")||!OwnLogin(LoginCommand(path)))throw new Exception("startup default/command");
  if(LoginCommand(path)!="\""+path+"\" --startup")throw new Exception("quoted command");
  try{LoginCommand(new string('a',261));throw new Exception("long command");}catch(System.IO.IOException){}
  if(Environment.OSVersion.Platform==PlatformID.Win32NT){
   string temp=@"Software\CUCKOO-Tests-"+Guid.NewGuid().ToString("N");
   try{
    using(var key=Registry.CurrentUser.CreateSubKey(temp)){
     if(key.GetValue(LoginName)!=null)throw new Exception("default off");
     SetLogin(key,path,true);SetLogin(key,path,true);
     if(key.ValueCount!=1||(string)key.GetValue(LoginName)!=LoginCommand(path))throw new Exception("startup ON");
     SetLogin(key,@"D:\CUCKOO.exe",true);
     if((string)key.GetValue(LoginName)!=LoginCommand(@"D:\CUCKOO.exe"))throw new Exception("move");
     SetLogin(key,path,false);SetLogin(key,path,false);
     if(key.ValueCount!=0)throw new Exception("startup OFF");
     key.SetValue(LoginName,"other");
     try{SetLogin(key,path,true);throw new Exception("overwrite");}catch(System.IO.IOException){}
     if((string)key.GetValue(LoginName)!="other")throw new Exception("collision");
    }
   }finally{Registry.CurrentUser.DeleteSubKeyTree(temp,false);}
  }
  Console.WriteLine("Login registration checks passed");
 }
}
