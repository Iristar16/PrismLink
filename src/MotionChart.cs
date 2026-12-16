using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System.Diagnostics;

namespace PrismLink;

// Changing content for Sunshine's variable-rate capture. Never infer the
// remote FPS from local render callbacks: the player has the real counters.
internal sealed class MotionChart : Control
{
    readonly Stopwatch watch = new();
    readonly Pen line = new(Brush.Parse("#3460A2"),1);
    readonly IBrush cyan = Brush.Parse("#43F2E0");
    readonly IBrush blue = Brush.Parse("#619AFF");
    public void Toggle(bool on)
    {
        IsVisible = on;
        if (!on) { watch.Stop(); return; }
        watch.Restart();
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Tick);
    }

    void Tick(TimeSpan _)
    {
        if (!watch.IsRunning || !IsEffectivelyVisible) return;
        InvalidateVisual();
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Tick);
    }

    public override void Render(DrawingContext ctx)
    {
        double w=Bounds.Width, h=Bounds.Height, s=watch.Elapsed.TotalSeconds;
        ctx.FillRectangle(Brush.Parse("#0E245A"),new Rect(Bounds.Size));
        for (int i=1;i<20;i++)
        {
            var x=w*i/20;
            ctx.DrawLine(line,new(x,h*.33),new(x,h*.80));
        }
        for (int j=0;j<3;j++)
        {
            var x=16+(w-32)*(.5+.5*Math.Sin(Math.PI*s*(j+1)));
            var y=h*(.41+j*.15);
            var brush=j==0?Brushes.White:j==1?cyan:blue;
            ctx.FillRectangle(brush, new Rect(x-4,y-12,8,24),2);
            for (int l=1;l<4;l++) ctx.DrawLine(new Pen(brush,1),new(x+l*3+4,y-12),new(x+l*3+4,y+12));
        }
    }
}
