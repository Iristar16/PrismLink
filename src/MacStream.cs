using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace PrismLink;

// macOS uses screen points here. Only query the Moonlight child, and only
// when Accessibility access has already been granted by the user.
internal static class MacStream
{
    const string AX="/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CF="/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string CG="/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string ObjC="/usr/lib/libobjc.A.dylib";
    [StructLayout(LayoutKind.Sequential)] struct Pair { public double X,Y; }
    [DllImport(AX)] static extern byte AXIsProcessTrusted();
    [DllImport(AX)] static extern nint AXUIElementCreateApplication(int pid);
    [DllImport(AX)] static extern int AXUIElementSetMessagingTimeout(nint target,float seconds);
    [DllImport(AX)] static extern int AXUIElementCopyAttributeValue(nint target,nint attr,out nint value);
    [DllImport(AX)] static extern byte AXValueGetValue(nint value,int type,out Pair pair);
    [DllImport(CF)] static extern nint CFStringCreateWithCString(nint allocator,string text,uint encoding);
    [DllImport(CF)] static extern void CFRelease(nint value);
    [DllImport(CF)] static extern byte CFBooleanGetValue(nint value);
    [DllImport(CG)] static extern nint CGEventCreate(nint source);
    [DllImport(CG)] static extern Pair CGEventGetLocation(nint evt);
    [DllImport(CG)] static extern nint CGEventCreateKeyboardEvent(nint source,ushort key,byte down);
    [DllImport(CG)] static extern void CGEventSetFlags(nint evt,ulong flags);
    [DllImport(CG)] static extern void CGEventPostToPid(int pid,nint evt);
    [DllImport(ObjC)] static extern nint sel_registerName(string name);
    [DllImport(ObjC)] static extern nint objc_getClass(string name);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] static extern nint Send(nint target,nint selector,nint value);
    [DllImport(ObjC)] static extern void objc_msgSend(nint target,nint selector,nint value);

    static nint Get(nint target,string name)
    {
        nint field=CFStringCreateWithCString(0,name,0x08000100);
        try { return AXUIElementCopyAttributeValue(target,field,out var result)==0?result:0; }
        finally { CFRelease(field); }
    }
    static bool Flag(nint target,string name)
    {
        var value=Get(target,name);
        if(value==0) return false;
        try { return CFBooleanGetValue(value)!=0; }
        finally { CFRelease(value); }
    }
    static bool Measure(nint window,string name,int type,out Pair pair)
    {
        pair=default;
        var value=Get(window,name);
        if(value==0) return false;
        try { return AXValueGetValue(value,type,out pair)!=0; }
        finally { CFRelease(value); }
    }

    public static StreamFrame? Read(int pid,bool toolbarActive)
    {
        if(AXIsProcessTrusted()==0) return null;
        var app=AXUIElementCreateApplication(pid);
        if(app==0) return null;
        nint window=0,evt=0;
        try
        {
            AXUIElementSetMessagingTimeout(app,0.08f);
            if(!toolbarActive && !Flag(app,"AXFrontmost")) return null;
            window=Get(app,"AXFocusedWindow");
            if(window==0 || Flag(window,"AXMinimized") ||
               !Measure(window,"AXPosition",1,out var pos) ||
               !Measure(window,"AXSize",2,out var size) || size.X<240 || size.Y<90) return null;
            bool full=Flag(window,"AXFullScreen");
            evt=CGEventCreate(0);
            if(evt==0) return null;
            var mouse=CGEventGetLocation(evt);
            int top=(int)pos.Y+(full?0:28);
            return new(pid,(int)(pos.X+size.X/2),top,1,full,(int)mouse.X,(int)mouse.Y);
        }
        finally { if(evt!=0) CFRelease(evt); if(window!=0) CFRelease(window); CFRelease(app); }
    }

    public static void FloatAboveStream(Window bar)
    {
        if(bar.TryGetPlatformHandle() is not {HandleDescriptor:"NSWindow",Handle:var window} || window==0) return;
        objc_msgSend(window,sel_registerName("setCollectionBehavior:"),1|256); // all spaces, full-screen auxiliary
        objc_msgSend(window,sel_registerName("setLevel:"),25);
    }

    public static void Toggle(int pid,bool toolbarActive)
    {
        if(Read(pid,toolbarActive)==null) return;
        if(toolbarActive)
        {
            var player=Send(objc_getClass("NSRunningApplication"),sel_registerName("runningApplicationWithProcessIdentifier:"),pid);
            if(player==0) return;
            objc_msgSend(player,sel_registerName("activateWithOptions:"),2);
        }
        (ushort key,ulong flag)[] keys=[(59,1UL<<18),(56,1UL<<17),(58,1UL<<19),(7,0)];
        ulong flags=0;
        void Post(ushort code,byte down)
        {
            var evt=CGEventCreateKeyboardEvent(0,code,down);
            if(evt==0) return;
            try { CGEventSetFlags(evt,flags); CGEventPostToPid(pid,evt); }
            finally { CFRelease(evt); }
        }
        foreach(var (code,flag) in keys) { flags|=flag; Post(code,1); }
        foreach(var (code,flag) in keys.Reverse()) { flags&=~flag; Post(code,0); }
    }
}
