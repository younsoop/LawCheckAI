using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
namespace LawCheckAI;
public static class NativeInput {
    public static readonly UIntPtr InjectionTag=new((uint)Random.Shared.Next(1,int.MaxValue));
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT {public int X,Y;public uint MouseData,Flags,Time;public UIntPtr ExtraInfo;}
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT {public ushort Vk,Scan;public uint Flags,Time;public UIntPtr ExtraInfo;}
    [StructLayout(LayoutKind.Explicit)] struct InputUnion {[FieldOffset(0)] public MOUSEINPUT Mouse;[FieldOffset(0)] public KEYBDINPUT Keyboard;}
    [StructLayout(LayoutKind.Sequential)] struct INPUT {public uint Type;public InputUnion Data;}
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,INPUT[] inputs,int size);
    static INPUT Key(ushort vk,bool up)=>new(){Type=1,Data=new InputUnion{Keyboard=new KEYBDINPUT{Vk=vk,Flags=(up?2u:0u)|((vk is 0x23 or 0x24 or 0x25 or 0x26 or 0x27)?1u:0u),ExtraInfo=InjectionTag}}};
    public static string Chord(ushort modifier,ushort key,int repeats=1){
        if(repeats<1||repeats>32)throw new ArgumentOutOfRangeException(nameof(repeats));
        var list=new System.Collections.Generic.List<INPUT>();
        if(modifier!=0)list.Add(Key(modifier,false));
        for(int i=0;i<repeats;i++){list.Add(Key(key,false));list.Add(Key(key,true));}
        if(modifier!=0)list.Add(Key(modifier,true));
        uint sent=SendInput((uint)list.Count,list.ToArray(),Marshal.SizeOf<INPUT>());
        int error=Marshal.GetLastWin32Error();
        if(sent!=(uint)list.Count){
            // Best-effort release of keys from a partially submitted chord; never retry the paste.
            if(sent>0){var release=modifier==0?new[]{Key(key,true)}:new[]{Key(key,true),Key(modifier,true)};SendInput((uint)release.Length,release,Marshal.SizeOf<INPUT>());}
            throw new InvalidOperationException($"Windows 입력 전송 실패 ({sent}/{list.Count}, 오류 {error}). 원래 편집기와 실행 권한이 같은지 확인하세요.");
        }
        return $"{sent}/{list.Count}";
    }
}
