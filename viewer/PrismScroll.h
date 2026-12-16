// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once
#include <cstdlib>
#include <cstdio>
#include <cstdint>

inline void prismReady(const char *key) {
    if (const char *path = std::getenv(key)) {
        if (auto file = std::fopen(path,"w")) std::fclose(file);
    }
}

struct PrismAxis {
    double carry = 0;
    uint32_t last = 0;
    short scale(float delta, int percent, uint32_t now) {
        if (percent == 100) return short(delta*120);
        if (now-last > 300 || carry*delta < 0) carry=0;
        last=now;
        carry += double(delta)*120*percent/100;
        short result = short(carry);
        carry -= result;
        return result;
    }
};

inline short prismScroll(float delta, unsigned axis, uint32_t now) {
    static PrismAxis axes[2];
    static const int percent = [] {
        prismReady("PRISM_SCROLL_READY");
        const char *value = std::getenv("PRISM_SCROLL");
        int n = value ? std::atoi(value) : 100;
        return n >= 10 && n <= 100 ? n : 100;
    }();
    return axes[axis].scale(delta,percent,now);
}
