// SPDX-License-Identifier: GPL-3.0-or-later
#include "PrismScroll.h"
#include <cassert>
int main() {
    PrismAxis axis;
    assert(axis.scale(1,25,1)==30);
    assert(axis.scale(-1,10,2)==-12);
    assert(axis.scale(1,100,3)==120);
    int sum=0;
    for(int i=0;i<64;i++) sum+=axis.scale(.015625f,25,i+4);
    assert(sum==30);
    assert(axis.scale(.015625f,25,90)==0);
    assert(axis.scale(.015625f,25,91)==0);
    assert(axis.scale(.015625f,25,405)==0);
    assert(axis.scale(-.03125f,25,406)==0);
    assert(axis.scale(-.03125f,25,407)==-1);
}
