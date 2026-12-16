using System.Runtime.InteropServices;

namespace PrismLink;

// Accumulate fractional pixels separately per axis and representation. Do not
// turn a slow gesture into either a complete stop or a full wheel notch.
internal sealed class ScrollScale(int percent)
{
    readonly long[] carry=new long[6];
    long last;
    public void Begin(long now,bool start)
    {
        if(start || now-last>300) Array.Clear(carry);
        last=now;
    }
    public long Map(int field,long value)
    {
        if(value==0 || percent==100) return value;
        if(Math.Sign(carry[field])!=Math.Sign(value)) carry[field]=0;
        // SDL divides pixel deltas by 10 and Moonlight caps the result at one
        // wheel step. Apply the limit first so fast flicks also slow down.
        if(field<2) value=Math.Clamp(value,-10,10);
        long scaled=Math.Clamp(value,int.MinValue,int.MaxValue)*percent+carry[field];
        carry[field]=scaled%100;
        return scaled/100;
    }
}

internal sealed class MacScroll : IDisposable
{
    const string CG="/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF="/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate nint Handler(nint proxy,uint type,nint evt,nint user);
    [DllImport(CG)] static extern nint CGEventTapCreateForPid(int pid,uint place,uint options,ulong mask,Handler handler,nint user);
    [DllImport(CG)] static extern void CGEventTapEnable(nint tap,byte enabled);
    [DllImport(CG)] static extern long CGEventGetIntegerValueField(nint evt,int field);
    [DllImport(CG)] static extern void CGEventSetIntegerValueField(nint evt,int field,long value);
    [DllImport(CF)] static extern nint CFMachPortCreateRunLoopSource(nint allocator,nint port,nint order);
    [DllImport(CF)] static extern nint CFRunLoopGetMain();
    [DllImport(CF)] static extern void CFRunLoopAddSource(nint loop,nint source,nint mode);
    [DllImport(CF)] static extern void CFRunLoopSourceInvalidate(nint source);
    [DllImport(CF)] static extern void CFMachPortInvalidate(nint port);
    [DllImport(CF)] static extern void CFRelease(nint obj);

    const int Wheel=22,Continuous=88,Phase=99;
    static readonly int[] Fields=[96,97,93,94,11,12]; // pixels, 16.16 fixed point, lines
    readonly ScrollScale scale;
    readonly Handler callback;
    nint tap,source;

    public MacScroll(int percent)
    {
        scale=new ScrollScale(Math.Clamp(percent,10,100));
        callback=Apply;
    }

    public bool Start(int pid)
    {
        if(tap!=0) return true;
        // Only scroll-wheel events delivered to the current Moonlight child.
        tap=CGEventTapCreateForPid(pid,0,0,1UL<<Wheel,callback,0);
        if(tap==0) return false;
        source=CFMachPortCreateRunLoopSource(0,tap,0);
        if(source==0) { Dispose(); return false; }
        var lib=NativeLibrary.Load(CF);
        try
        {
            nint mode=Marshal.ReadIntPtr(NativeLibrary.GetExport(lib,"kCFRunLoopCommonModes"));
            CFRunLoopAddSource(CFRunLoopGetMain(),source,mode);
            CGEventTapEnable(tap,1);
            return true;
        }
        finally { NativeLibrary.Free(lib); }
    }

    nint Apply(nint proxy,uint type,nint evt,nint user)
    {
        if(type==0xfffffffe && tap!=0) CGEventTapEnable(tap,1);
        if(type!=Wheel || evt==0 || CGEventGetIntegerValueField(evt,Continuous)==0) return evt;
        scale.Begin(Environment.TickCount64,(CGEventGetIntegerValueField(evt,Phase)&1)!=0);
        for(int i=0;i<Fields.Length;i++)
        {
            long delta=CGEventGetIntegerValueField(evt,Fields[i]);
            if(delta!=0) CGEventSetIntegerValueField(evt,Fields[i],scale.Map(i,delta));
        }
        return evt;
    }

    public void Dispose()
    {
        if(source!=0) { CFRunLoopSourceInvalidate(source); CFRelease(source); source=0; }
        if(tap!=0) { CFMachPortInvalidate(tap); CFRelease(tap); tap=0; }
        GC.KeepAlive(callback);
    }
}
