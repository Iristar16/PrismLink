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

    public static bool Trusted => AXIsProcessTrusted()!=0;
    [StructLayout(LayoutKind.Sequential)] struct Rect { public Pair Origin,Size; }
    [DllImport(CG)] static extern nint CGWindowListCopyWindowInfo(uint options,uint relative);
    [DllImport(CG)] static extern byte CGRectMakeWithDictionaryRepresentation(nint dictionary,out Rect rect);
    [DllImport(CG)] static extern int CGGetDisplaysWithPoint(Pair point,uint max,out uint display,out uint count);
    [DllImport(CG)] static extern Rect CGDisplayBounds(uint display);
    [DllImport(CF)] static extern nint CFArrayGetCount(nint array);
    [DllImport(CF)] static extern nint CFArrayGetValueAtIndex(nint array,nint index);
    [DllImport(CF)] static extern nint CFDictionaryGetValue(nint dictionary,nint key);
    [DllImport(CF)] static extern byte CFNumberGetValue(nint number,int type,out int value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] static extern byte IsActive(nint app,nint selector);

    // The system window list can supply geometry when SDL exposes no focused AX window.
    // Only inspect PID, layer and bounds. Never request window images or titles.
    static bool Bounds(int pid,out Pair pos,out Pair size)
    {
        pos=size=default;
        nint windows=CGWindowListCopyWindowInfo(1|16,0);
        if(windows==0) return false;
        var owner=CFStringCreateWithCString(0,"kCGWindowOwnerPID",0x08000100);
        var layer=CFStringCreateWithCString(0,"kCGWindowLayer",0x08000100);
        var bounds=CFStringCreateWithCString(0,"kCGWindowBounds",0x08000100);
        try
        {
            for(nint i=0;i<CFArrayGetCount(windows);i++)
            {
                var dict=CFArrayGetValueAtIndex(windows,i);
                var process=CFDictionaryGetValue(dict,owner);
                if(process==0 || CFNumberGetValue(process,3,out var id)==0 || id!=pid) continue;
                var level=CFDictionaryGetValue(dict,layer);
                if(level==0 || CFNumberGetValue(level,3,out var n)==0 || n!=0) continue;
                var box=CFDictionaryGetValue(dict,bounds);
                if(box==0 || CGRectMakeWithDictionaryRepresentation(box,out var rect)==0 ||
                   rect.Size.X<240 || rect.Size.Y<90) continue;
                pos=rect.Origin;
                size=rect.Size;
                return true;
            }
            return false;
        }
        finally { CFRelease(owner); CFRelease(layer); CFRelease(bounds); CFRelease(windows); }
    }

    public static StreamFrame? Read(int pid,bool toolbarActive)
    {
        if(!Trusted) return null;
        var player=Send(objc_getClass("NSRunningApplication"),sel_registerName("runningApplicationWithProcessIdentifier:"),pid);
        if(player==0 || (!toolbarActive && IsActive(player,sel_registerName("isActive"))==0)) return null;
        var app=AXUIElementCreateApplication(pid);
        if(app==0) return null;
        nint window=0,evt=0;
        try
        {
            AXUIElementSetMessagingTimeout(app,0.08f);
            window=Get(app,"AXFocusedWindow");
            if(window!=0 && Flag(window,"AXMinimized")) return null;
            Pair pos=default,size=default;
            if((window==0 || !Measure(window,"AXPosition",1,out pos) ||
                !Measure(window,"AXSize",2,out size) || size.X<240 || size.Y<90) &&
               !Bounds(pid,out pos,out size)) return null;
            bool full=window!=0 && Flag(window,"AXFullScreen");
            var center=new Pair { X=pos.X+size.X/2,Y=pos.Y+size.Y/2 };
            int top=(int)pos.Y;
            // Borderless SDL windows often do not set AXFullScreen.
            if(CGGetDisplaysWithPoint(center,1,out var display,out var count)==0 && count!=0)
            {
                var screen=CGDisplayBounds(display);
                var inset=pos.Y-screen.Origin.Y;
                full|=Math.Abs(size.X-screen.Size.X)<3 && inset>=-2 && inset<=48 &&
                      Math.Abs(size.Y+inset-screen.Size.Y)<3;
                if(full && inset>=0 && inset<=48) top=(int)screen.Origin.Y;
            }
            evt=CGEventCreate(0);
            if(evt==0) return null;
            var mouse=CGEventGetLocation(evt);
            return new(pid,(int)center.X,top,1,full,(int)mouse.X,(int)mouse.Y,full?44:32);
        }
        finally { if(evt!=0) CFRelease(evt); if(window!=0) CFRelease(window); CFRelease(app); }
    }

    public static void FloatAboveStream(Window bar)
    {
        if(bar.TryGetPlatformHandle() is not {HandleDescriptor:"NSWindow",Handle:var window} || window==0) return;
        objc_msgSend(window,sel_registerName("setCollectionBehavior:"),1|256); // all spaces, full-screen auxiliary
        objc_msgSend(window,sel_registerName("setLevel:"),26);
        if(bar.IsVisible) objc_msgSend(window,sel_registerName("orderFrontRegardless"),0);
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
