#pragma once
#include <cstdint>
#include <initializer_list>
#include <optional>

namespace edit_capture {
// Physical screen pixels. Monitor origins can be negative.
struct Bounds {
    std::int64_t left, top, right, bottom;
    constexpr std::int64_t width() const { return right - left; }
    constexpr std::int64_t height() const { return bottom - top; }
};

struct Crop {
    unsigned x, y, width, height;
};

// WGC can already be client-sized. Otherwise the source must correspond to
// a measured window rectangle. Never infer title-bar height by centering.
inline std::optional<Crop> clientCrop(int w, int h, Bounds client, Bounds visible, Bounds outer) {
    if (w < 2 || h < 2 || w > 3840 || h > 2160 ||
        client.width() < 2 || client.height() < 2 ||
        client.width() > w || client.height() > h) return std::nullopt;
    const auto cw = static_cast<unsigned>(client.width());
    const auto ch = static_cast<unsigned>(client.height());
    if (client.width() == w && client.height() == h) return Crop{0, 0, cw, ch};
    // DWM excludes invisible resize margins. GetWindowRect may include them.
    for (auto frame : {visible, outer}) {
        if (frame.width() != w || frame.height() != h ||
            client.left < frame.left || client.top < frame.top ||
            client.right > frame.right || client.bottom > frame.bottom) continue;
        return Crop{static_cast<unsigned>(client.left - frame.left),
                    static_cast<unsigned>(client.top - frame.top), cw, ch};
    }
    return std::nullopt;
}
}
