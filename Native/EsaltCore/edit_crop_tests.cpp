#include "edit_crop.h"
#include <cstdio>

using namespace edit_capture;
namespace {
int failures = 0;
void check(bool valid, const char* name) {
    if (!valid) { std::fprintf(stderr, "Failed: %s\n", name); ++failures; }
}
bool matches(std::optional<Crop> c, unsigned x, unsigned y, unsigned w, unsigned h) {
    return c && c->x == x && c->y == y && c->width == w && c->height == h;
}
}

int main() {
    const Bounds client{0, 0, 1920, 1080};
    const Bounds visible{-1, -31, 1921, 1081};
    const Bounds outer{-8, -38, 1928, 1088};
    check(matches(clientCrop(1922, 1112, client, visible, outer), 1, 31, 1920, 1080),
          "Preview 2: 1922x1112 window with asymmetric title bar");
    check(matches(clientCrop(1920, 1080, client, visible, outer), 0, 0, 1920, 1080),
          "already client-sized");
    check(matches(clientCrop(1936, 1126, client, visible, outer), 8, 38, 1920, 1080),
          "WGC includes resize margins");
    check(matches(clientCrop(1283, 765, {-1920, -200, -640, 520}, {}, {-1921, -243, -638, 522}),
                  1, 43, 1280, 720), "negative monitor coordinates, odd outer size, no DWM");
    check(matches(clientCrop(2564, 1504, {12, 72, 2572, 1512}, {10, 10, 2574, 1514}, {}),
                  2, 62, 2560, 1440), "scaled non-client area");
    check(!clientCrop(1922, 1112, client, {}, outer), "unknown origin");
    check(!clientCrop(1922, 1112, client, {1, 0, 1923, 1112}, {}), "client left of frame");
    check(!clientCrop(1922, 1112, client, {-1, -33, 1921, 1079}, {}), "bottom outside");
    check(!clientCrop(1280, 720, client, {}, {}), "window smaller than client");
    check(!clientCrop(1922, 1112, {}, visible, outer), "empty client");
    check(!clientCrop(8000, 4500, client, {0, 0, 8000, 4500}, {}), "source cap");
    check(matches(clientCrop(1280, 720, {0, 0, 1280, 720}, {}, {}), 0, 0, 1280, 720),
          "real 720p stays 720p for the profile check");
    return failures ? 1 : 0;
}
