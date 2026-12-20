using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace LawCheckAI;

// Only the OC is persisted. Windows DPAPI binds the encrypted data to the current user.
// Do not put OC values in settings.json, WebView responses, logs, or distribution archives.
public sealed record OcLoad(string Value,bool Saved,bool Error);
public static class OcStore {
    static readonly byte[] Entropy=Encoding.UTF8.GetBytes("LawCheckAI.OC.v1");
    public static string PathFor(string root)=>Path.Combine(root,"law_oc.dpapi");
    public static OcLoad Load(string root){
        var path=PathFor(root);
        if(!File.Exists(path))return new("",false,false);
        if(!OperatingSystem.IsWindows())return new("",false,true);
        byte[]? raw=null;
        try{
            if(new FileInfo(path).Length>16384)throw new InvalidDataException();
            raw=ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy,DataProtectionScope.CurrentUser);
            var oc=new UTF8Encoding(false,true).GetString(raw);
            if(!Valid(oc))throw new InvalidDataException();
            return new(oc,true,false);
        }catch{return new("",false,true);}
        finally{if(raw!=null)CryptographicOperations.ZeroMemory(raw);}
    }
    static bool Valid(string value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=512&&!System.Linq.Enumerable.Any(value,char.IsControl);
    public static void Save(string root,string value){
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("OC 저장은 Windows 전용입니다.");
        if(!Valid(value))throw new InvalidOperationException("OC 인증값이 비어 있거나 형식이 올바르지 않습니다.");
        byte[] raw=Encoding.UTF8.GetBytes(value);
        byte[] protectedBytes;
        try{protectedBytes=ProtectedData.Protect(raw,Entropy,DataProtectionScope.CurrentUser);}
        finally{CryptographicOperations.ZeroMemory(raw);}
        Directory.CreateDirectory(root);
        var path=PathFor(root);var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,protectedBytes);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Clear(string root){if(Directory.Exists(root))File.Delete(PathFor(root));}
}
