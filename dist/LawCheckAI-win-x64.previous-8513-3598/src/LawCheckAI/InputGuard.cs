using System;
using System.Runtime.InteropServices;
using System.Threading;
namespace LawCheckAI;

// A short-lived, non-intercepting input guard for the explicit automatic paste
// operation. No key codes, typed text, mouse coordinates, window names or
// contents are stored. Only the categories of potentially disruptive events.
public sealed class InputGuard : IDisposable {
    [Flags] public enum Change { None=0, Keyboard=1, MouseButtonOrWheel=2, Foreground=4, Startup=8, MonitorFailure=16 }
    const int WH_KEYBOARD_LL=13, WH_MOUSE_LL=14;
    const uint WM_MOUSEMOVE=0x0200, WM_QUIT=0x0012, EVENT_SYSTEM_FOREGROUND=3;
    const uint LLKHF_INJECTED=0x10;
    readonly IntPtr original;
    readonly UIntPtr injectionTag;
    readonly Thread worker;
    readonly ManualResetEventSlim started=new(false);
    readonly HookProc keyboardProc,mouseProc;
    readonly WinEventProc foregroundProc;
    IntPtr keyboardHook,mouseHook,foregroundHook;
    int changes,active,disposed;
    uint threadId;
    public Change Changes=>(Change)Volatile.Read(ref changes);
    public bool Active=>Volatile.Read(ref active)==1;
    public bool Unchanged=>Active&&Changes==Change.None;
    public static bool IsOwnKeyboard(uint flags,UIntPtr eventTag,UIntPtr ownTag)=>
        (flags&LLKHF_INJECTED)!=0&&eventTag==ownTag&&ownTag!=UIntPtr.Zero;
    public static bool IsDisruptiveMouse(uint message)=>message!=WM_MOUSEMOVE;
    public void Mark(Change change)=>Interlocked.Or(ref changes,(int)change);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate IntPtr HookProc(int code,IntPtr wParam,IntPtr lParam);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void WinEventProc(IntPtr hook,uint evt,IntPtr hwnd,int objectId,int childId,uint thread,uint time);
    [StructLayout(LayoutKind.Sequential)] struct POINT {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct MSG {public IntPtr Hwnd;public uint Message;public UIntPtr WParam;public IntPtr LParam;public uint Time;public POINT Pt;public uint Private;}
    [DllImport("user32.dll",EntryPoint="SetWindowsHookExW",ExactSpelling=true,SetLastError=true)] static extern IntPtr SetWindowsHookEx(int id,HookProc proc,IntPtr module,uint thread);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEventProc proc,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll",EntryPoint="GetMessageW",ExactSpelling=true)] static extern int GetMessage(out MSG msg,IntPtr hwnd,uint min,uint max);
    [DllImport("user32.dll",EntryPoint="PeekMessageW",ExactSpelling=true)] static extern bool PeekMessage(out MSG msg,IntPtr hwnd,uint min,uint max,uint remove);
    [DllImport("user32.dll",EntryPoint="PostThreadMessageW",ExactSpelling=true,SetLastError=true)] static extern bool PostThreadMessage(uint thread,uint msg,UIntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll",EntryPoint="DispatchMessageW",ExactSpelling=true)] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll",EntryPoint="GetModuleHandleW",ExactSpelling=true,CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    InputGuard(IntPtr original,UIntPtr injectionTag){
        this.original=original;this.injectionTag=injectionTag;
        keyboardProc=Keyboard;mouseProc=Mouse;foregroundProc=Foreground;
        worker=new Thread(Run){IsBackground=true,Name="LawCheck paste input guard"};
        worker.Start();
    }
    public static InputGuard? TryStart(IntPtr original,UIntPtr injectionTag){
        if(!OperatingSystem.IsWindows()||original==IntPtr.Zero)return null;
        InputGuard? guard=null;
        try{
            guard=new(original,injectionTag);
            if(guard.started.Wait(800)&&guard.Active)return guard;
        }catch{}
        guard?.Dispose();return null;
    }
    void Run(){
        try{
            threadId=GetCurrentThreadId();
            PeekMessage(out _,IntPtr.Zero,0,0,0);
            if(Volatile.Read(ref disposed)!=0)return;
            var module=GetModuleHandle(null);
            keyboardHook=SetWindowsHookEx(WH_KEYBOARD_LL,keyboardProc,module,0);
            mouseHook=SetWindowsHookEx(WH_MOUSE_LL,mouseProc,module,0);
            foregroundHook=SetWinEventHook(EVENT_SYSTEM_FOREGROUND,EVENT_SYSTEM_FOREGROUND,IntPtr.Zero,foregroundProc,0,0,0);
            if(keyboardHook==IntPtr.Zero||mouseHook==IntPtr.Zero||foregroundHook==IntPtr.Zero){Mark(Change.MonitorFailure);return;}
            if(GetForegroundWindow()!=original)Mark(Change.Foreground);
            // A button already held could make movement a drag without a new down event.
            foreach(int button in new[]{1,2,4,5,6})if((GetAsyncKeyState(button)&0x8000)!=0)Mark(Change.MouseButtonOrWheel);
            if(Volatile.Read(ref disposed)!=0)return;
            Volatile.Write(ref active,1);started.Set();
            while(Volatile.Read(ref disposed)==0&&GetMessage(out var message,IntPtr.Zero,0,0)>0){TranslateMessage(ref message);DispatchMessage(ref message);}
        }catch{Mark(Change.MonitorFailure);}
        finally{
            Volatile.Write(ref active,0);
            if(foregroundHook!=IntPtr.Zero)UnhookWinEvent(foregroundHook);
            if(mouseHook!=IntPtr.Zero)UnhookWindowsHookEx(mouseHook);
            if(keyboardHook!=IntPtr.Zero)UnhookWindowsHookEx(keyboardHook);
            started.Set();
        }
    }
    IntPtr Keyboard(int code,IntPtr wParam,IntPtr lParam){
        try{
            if(code>=0){
                // Inspect only the injection marker and event flags, never Vk/Scan.
                uint flags=unchecked((uint)Marshal.ReadInt32(lParam,8));
                IntPtr marker=Marshal.ReadIntPtr(lParam,16);
                UIntPtr tag=IntPtr.Size==8?new UIntPtr(unchecked((ulong)marker.ToInt64())):new UIntPtr(unchecked((uint)marker.ToInt32()));
                if(!IsOwnKeyboard(flags,tag,injectionTag))Mark(Change.Keyboard);
            }
        }catch{Mark(Change.MonitorFailure);}
        return CallNextHookEx(IntPtr.Zero,code,wParam,lParam);
    }
    IntPtr Mouse(int code,IntPtr wParam,IntPtr lParam){
        if(code>=0&&IsDisruptiveMouse(unchecked((uint)wParam.ToInt64())))Mark(Change.MouseButtonOrWheel);
        return CallNextHookEx(IntPtr.Zero,code,wParam,lParam);
    }
    void Foreground(IntPtr hook,uint evt,IntPtr hwnd,int objectId,int childId,uint thread,uint time){
        if(hwnd!=original)Mark(Change.Foreground);
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        Volatile.Write(ref active,0);
        if(threadId!=0)PostThreadMessage(threadId,WM_QUIT,UIntPtr.Zero,IntPtr.Zero);
        // Background thread also checks disposed before entering the loop.
        if(worker!=Thread.CurrentThread)worker.Join(1000);
    }
}
