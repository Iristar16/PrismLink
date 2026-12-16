// SPDX-License-Identifier: GPL-3.0-or-later
#include "PrismControls.mm"
#include <cassert>
int main(int, char**) {
    @autoreleasepool {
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
        assert(panel.contentView.subviews.count==2);
        auto click = [&](int i) {
            NSButton *button = (NSButton*)panel.contentView.subviews[i];
            [button performClick:nil];
            nextCheck=nextToggle=0;
            return prismDisplayTick(video);
        };
        assert(!click(1));
        assert(click(0));
        assert(SDL_SetWindowFullscreen(video, SDL_WINDOW_FULLSCREEN_DESKTOP)==0);
        for(int i=0;i<25;i++){ SDL_PumpEvents(); prismDisplayTick(video); SDL_Delay(50); }
        NSLog(@"visible %d active %d parent %d time left %f",panel.visible,NSApp.active,panel.parentWindow.visible,hideTime-NSProcessInfo.processInfo.systemUptime);
        hideTime=NSProcessInfo.processInfo.systemUptime+1;
        nextCheck=0;
        prismDisplayTick(video);
        assert(panel.visible);
        assert(click(1));
        assert(SDL_SetWindowFullscreen(video, 0)==0);
        prismDisplayStop();
        assert(!panel);
        SDL_DestroyWindow(video);
        SDL_Quit();
    }
}
