// SPDX-License-Identifier: GPL-3.0-or-later
// PrismLink additions to Moonlight Qt 6.2.0, 2026-12-16.
// This file is built into the viewer. No other process's events are observed.
#import <Cocoa/Cocoa.h>
#import <QuartzCore/QuartzCore.h>
#include <cmath>
#include "PrismScroll.h"
#include <SDL.h>
#include <SDL_syswm.h>

@interface PLDisplayPanel : NSPanel
@property(nonatomic) NSInteger requestedMode;
@end

@implementation PLDisplayPanel
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
- (void)choose:(NSButton *)sender { self.requestedMode = sender.tag; }
@end

static PLDisplayPanel *panel;
static NSTimeInterval hideTime, nextCheck, nextToggle;
static bool started, didReport;

static void makePanel()
{
    const BOOL english = [NSProcessInfo.processInfo.environment[@"PRISM_LANG"] isEqualToString:@"en"];
    panel = [[PLDisplayPanel alloc] initWithContentRect:NSMakeRect(0,0,248,46)
        styleMask:NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel
        backing:NSBackingStoreBuffered defer:NO];
    panel.releasedWhenClosed = NO;
    panel.opaque = NO;
    panel.backgroundColor = NSColor.clearColor;
    panel.hasShadow = YES;
    panel.hidesOnDeactivate = YES;
    panel.collectionBehavior = NSWindowCollectionBehaviorFullScreenAuxiliary |
                               NSWindowCollectionBehaviorTransient;
    panel.contentView.wantsLayer = YES;
    panel.contentView.layer.cornerRadius = 12;
    panel.contentView.layer.backgroundColor = [NSColor colorWithSRGBRed:.08 green:.13 blue:.23 alpha:.97].CGColor;
    for (int i=0; i<2; i++) {
        NSString *label = i == 0 ? (english ? @"Full screen" : @"全屏") : (english ? @"Window" : @"窗口");
        NSButton *button = [NSButton buttonWithTitle:label target:panel action:@selector(choose:)];
        button.tag = i+1;
        button.frame = NSMakeRect(6+120*i,6,116,34);
        button.bordered = NO;
        button.font = [NSFont systemFontOfSize:14 weight:NSFontWeightSemibold];
        button.contentTintColor = NSColor.whiteColor;
        button.appearance = [NSAppearance appearanceNamed:NSAppearanceNameDarkAqua];
        button.wantsLayer = YES;
        button.layer.cornerRadius = 8;
        [panel.contentView addSubview:button];
    }

}

// Called by the SDL UI thread. Defer toggles until AppKit finishes handling the click.
bool prismDisplayTick(SDL_Window *video)
{
    @autoreleasepool {
        NSTimeInterval now = NSProcessInfo.processInfo.systemUptime;
        if (now < nextCheck) return false;
        nextCheck = now + .04;
        SDL_SysWMinfo wm = {};
        SDL_VERSION(&wm.version);
        if (!SDL_GetWindowWMInfo(video,&wm) || wm.subsystem != SDL_SYSWM_COCOA) return false;
        NSWindow *window = wm.info.cocoa.window;
        if (!window || !window.visible || window.miniaturized || !NSApp.active) {
            [panel orderOut:nil];
            return false;
        }
        BOOL full = (SDL_GetWindowFlags(video) & SDL_WINDOW_FULLSCREEN) != 0;
        if (panel.requestedMode) {
            NSInteger request = panel.requestedMode;
            panel.requestedMode = 0;
            if (now >= nextToggle && (request==1) != full) {
                nextToggle = now + .8;
                hideTime = now + 4;
                return true;
            }
        }
        NSRect view = [window convertRectToScreen:[window.contentView convertRect:window.contentView.bounds toView:nil]];
        CGFloat x = NSMidX(view), top = NSMaxY(view);
        CGFloat inset = full ? 48 : 8;
        NSPoint mouse = NSEvent.mouseLocation;
        if (!started) { started=true; hideTime=now+4; }
        if (fabs(mouse.x-x)<190 && mouse.y>=top-inset-58 && mouse.y<=top+48)
            hideTime = now + .6;
        if (now >= hideTime) {
            if (panel.visible) [panel orderOut:nil];
            return false;
        }
        if (!panel) makePanel();
        // AppKit can detach a child when orderOut: hides it or Spaces change.
        if (panel.parentWindow != window) {
            [panel.parentWindow removeChildWindow:panel];
            [window addChildWindow:panel ordered:NSWindowAbove];
        }
        NSPoint origin = NSMakePoint(round(x-124),round(top-inset-46));
        if (!NSEqualPoints(panel.frame.origin,origin)) [panel setFrameOrigin:origin];
        for (NSView *button in panel.contentView.subviews) {
            BOOL selected = (button.tag==1) == full;
            button.layer.backgroundColor = selected ? NSColor.systemBlueColor.CGColor : NSColor.clearColor.CGColor;
        }
        if (!panel.visible) [panel orderFront:nil];
        if (panel.visible && !didReport) { prismReady("PRISM_PANEL_READY"); didReport=true; }
        if (NSPointInRect(mouse,panel.frame)) [NSCursor.arrowCursor set];
        return false;
    }
}

void prismDisplayStop()
{
    if (panel) {
        [panel.parentWindow removeChildWindow:panel];
        [panel orderOut:nil];
        [panel close];
#if !__has_feature(objc_arc)
        [panel release];
#endif
        panel=nil;
    }
    started=didReport=false;
    nextCheck=hideTime=nextToggle=0;
}
