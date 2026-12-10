// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once
#include <array>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <memory>
#include <string_view>
#include <vector>

using Bytes = std::vector<uint8_t>;
constexpr size_t MaxEncoded = 32 * 1024 * 1024;
constexpr size_t MaxPixels = 16 * 1024 * 1024;

inline bool dimensions(int64_t w, int64_t h) {
    return w > 0 && h > 0 && w <= 16384 && h <= 16384 && w * h <= MaxPixels;
}

inline uint32_t le32(const uint8_t* bytes) {
    return uint32_t(bytes[0]) | (uint32_t(bytes[1]) << 8) | (uint32_t(bytes[2]) << 16) | (uint32_t(bytes[3]) << 24);
}

inline bool emit(const void* bytes, size_t count) {
    return fwrite(bytes, 1, count, stdout) == count;
}

inline bool header(uint32_t w, uint32_t h) {
    const uint8_t data[] = {uint8_t(w), uint8_t(w >> 8), 0, 0, uint8_t(h), uint8_t(h >> 8), 0, 0};
    return emit(data, sizeof(data));
}

inline bool frame(const Bytes& in, uint32_t& w, uint32_t& h) {
    if (in.size() < 8) return false;
    w = le32(in.data()); h = le32(in.data() + 4);
    return dimensions(w, h) && in.size() == 8 + size_t(w) * h * 4;
}

template<class T, void (*Free)(T*)>
using resource = std::unique_ptr<T, decltype(Free)>;
