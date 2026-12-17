// SPDX-License-Identifier: GPL-3.0-or-later
#import <Cocoa/Cocoa.h>
static NSPoint cursor;
@interface TestEvent : NSEvent
@end
@implementation TestEvent
+ (NSPoint)mouseLocation { return cursor; }
@end
#define PRISM_PANEL_TEST
#include <vector>
static std::vector<int> events;
enum { KEY_ACTION_DOWN=3, KEY_ACTION_UP=4, MODIFIER_CTRL=2, MODIFIER_SHIFT=1, MODIFIER_ALT=4 };
static int LiSendKeyboardEvent(short key, char action, char) {
    events.push_back(action == KEY_ACTION_DOWN ? key : -key);
    return 0;
}
#define NSEvent TestEvent
#include "PrismControls.mm"
#undef NSEvent
#include <cassert>
int main(int, char**) {
    @autoreleasepool {
        cursor=NSMakePoint(-10000,-10000);
        assert(SDL_Init(SDL_INIT_VIDEO)==0);
        [NSApp setActivationPolicy:NSApplicationActivationPolicyRegular];
        [NSApp activateIgnoringOtherApps:YES];
        auto video = SDL_CreateWindow("PrismViewer test",SDL_WINDOWPOS_CENTERED,
                     SDL_WINDOWPOS_CENTERED,640,480,SDL_WINDOW_SHOWN);
        assert(video);
        for(int i=0;i<100 && !panel.visible;i++) {
            SDL_PumpEvents();
            prismDisplayTick(video);
            SDL_Delay(50);
        }
        assert(panel.visible && panel.parentWindow);
        assert(panel.contentView.subviews.count==4);
        auto click = [&](int i) {
            NSButton *button = (NSButton*)panel.contentView.subviews[i];
            [button performClick:nil];
            nextCheck=nextToggle=0;
            return prismDisplayTick(video);
        };
        assert(!click(2));
        assert(events==std::vector<int>({162,160,164,112,-112,-164,-160,-162}));
        events.clear();
        assert(!click(1));
        assert(click(0));
        assert(SDL_SetWindowFullscreen(video, SDL_WINDOW_FULLSCREEN_DESKTOP)==0);
        for(int i=0;i<25;i++){ SDL_PumpEvents(); prismDisplayTick(video); SDL_Delay(50); }
        NSLog(@"visible %d active %d parent %d time left %f",panel.visible,NSApp.active,panel.parentWindow.visible,hideTime-NSProcessInfo.processInfo.systemUptime);
        SDL_SysWMinfo wm = {};
        SDL_VERSION(&wm.version);
        assert(SDL_GetWindowWMInfo(video,&wm));
        NSWindow *window=wm.info.cocoa.window;
        NSRect frame=window.frame;
        hideTime=0;
        nextCheck=0;
        prismDisplayTick(video);
        assert(!panel.visible);
        cursor=NSMakePoint(NSMidX(frame),NSMaxY(frame)-12);
        nextCheck=0;
        prismDisplayTick(video);
        assert(panel.visible && panel.parentWindow==window);
        assert(!click(3));
        assert(events==std::vector<int>({162,160,164,113,-113,-164,-160,-162}));
        assert(click(1));
        assert(SDL_SetWindowFullscreen(video, 0)==0);
        prismDisplayStop();
        assert(!panel);
        SDL_DestroyWindow(video);
        SDL_Quit();
    }
}
