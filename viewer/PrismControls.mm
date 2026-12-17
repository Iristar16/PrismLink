// SPDX-License-Identifier: GPL-3.0-or-later
// PrismLink additions to Moonlight Qt 6.2.0, 2026-12-17.
// This file is built into the viewer. No other process's events are observed.
#import <Cocoa/Cocoa.h>
#import <QuartzCore/QuartzCore.h>
#include <cmath>
#include "PrismScroll.h"
#include <SDL.h>
#include <SDL_syswm.h>
#ifndef PRISM_PANEL_TEST
#include <Limelight.h>
#endif

// Only send through this session's input channel. Sunshine indexes displays from F1.
static void switchScreen(int screen)
{
    if (screen != 1 && screen != 2) return;
    const short keys[] = {0xA2, 0xA0, 0xA4, short(0x70 + screen - 1)};
    const char mods[] = {0, MODIFIER_CTRL, MODIFIER_CTRL | MODIFIER_SHIFT,
                         MODIFIER_CTRL | MODIFIER_SHIFT | MODIFIER_ALT};
    int sent = 0;
    while (sent < 4 && LiSendKeyboardEvent(keys[sent], KEY_ACTION_DOWN, mods[sent]) == 0)
        ++sent;
    while (sent) {
        --sent;
        LiSendKeyboardEvent(keys[sent], KEY_ACTION_UP, mods[sent]);
    }
}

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
    panel = [[PLDisplayPanel alloc] initWithContentRect:NSMakeRect(0,0,424,46)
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
    NSArray *labels = english ? @[@"Full screen", @"Window", @"Screen 1", @"Screen 2"] :
                                @[@"全屏", @"窗口", @"屏幕 1", @"屏幕 2"];
    for (int i=0; i<4; i++) {
        NSString *label = labels[i];
        NSButton *button = [NSButton buttonWithTitle:label target:panel action:@selector(choose:)];
        button.tag = i+1;
        button.frame = NSMakeRect(6+102*i+(i>=2?8:0),6,98,34);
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
            if (request==3 || request==4) {
                if (now >= nextToggle) {
                    nextToggle = now + .4;
                    switchScreen(int(request-2));
                }
            } else if (now >= nextToggle && (request==1) != full) {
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
        if (fabs(mouse.x-x)<228 && mouse.y>=top-inset-58 && mouse.y<=top+48)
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
        NSPoint origin = NSMakePoint(round(x-212),round(top-inset-46));
        if (!NSEqualPoints(panel.frame.origin,origin)) [panel setFrameOrigin:origin];
        for (NSView *button in panel.contentView.subviews) {
            BOOL selected = button.tag == (full ? 1 : 2);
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
